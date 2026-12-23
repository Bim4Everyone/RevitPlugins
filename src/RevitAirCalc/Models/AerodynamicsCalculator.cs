using System.Globalization;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.ExternalService;
using Autodesk.Revit.DB.Mechanical;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.SharedParams;
using dosymep.Bim4Everyone.Templates;
using dosymep.Revit;

using static RevitAirCalc.Models.FittingCalculator;

namespace RevitAirCalc.Models;

/// <summary>
/// Выполняет расчёт одной вентиляционной системы в Revit и формирует строки отчёта.
/// </summary>
/// <param name="repository">Доступ к активному документу Revit.</param>
internal sealed class AerodynamicsCalculator(RevitRepository repository) {
    private static readonly Guid CoefficientServerId = new("5a598293-1504-46cc-a9c0-de55c82848b9");
    private const string FixedLossServerId = "46245996-eebb-4536-ac17-9c1cd917d8cf";
    private readonly SharedParamsConfig _parameters = SharedParamsConfig.Instance;

    /// <summary>
    /// Устанавливает метод потерь, рассчитывает и записывает КМС, затем читает потери по обновлённым секциям.
    /// При ошибке отдельного элемента продолжает обход. В отчёт добавляет строку с причиной пропуска.
    /// </summary>
    /// <param name="systemId">Идентификатор системы воздуховодов в активном документе.</param>
    /// <param name="transactionName">Название операций расчёта в журнале отмены Revit.</param>
    /// <returns>Плотность воздуха, построчный отчёт и итог по диктующему пути.</returns>
    public CalculationReport Calculate(ElementId systemId, string transactionName) {
        Document document = repository.Document;
        var system = (MechanicalSystem) document.GetElement(systemId);
        var network = system.DuctNetwork.Cast<Element>().ToArray();
        if(network.SelectMany(Connectors)
            .Any(connector => connector.Shape == ConnectorProfileType.Oval)) {
            throw new ReportException("Oval");
        }

        var elements = network
            .Where(element => element.InAnyCategory([BuiltInCategory.OST_DuctFitting,
                BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_DuctTerminal]))
            .OrderBy(element => element.UniqueId, StringComparer.Ordinal)
            .Select(element => element.Id).ToArray();
        EnsureEditable(document, network.Select(element => element.Id));
        using var group = new TransactionGroup(document, transactionName);
        if(group.Start() != TransactionStatus.Started) {
            throw new ReportException("CalculationError");
        }
        ProjectParameters.Create(document.Application).SetupRevitParams(document,
            [_parameters.VISCrossSection, _parameters.VISLocalResistanceCoef, _parameters.VISPressureLoss]);
        var schema = GetCoefficientSchema();
        ApplyMethod(document, elements, transactionName);

        // Revit обновляет расчётные секции после завершения транзакции смены метода потерь.
        system = (MechanicalSystem) document.GetElement(systemId);
        if(ReadPath(system).Count == 0) {
            throw new ReportException("NoPath");
        }
        var fittings = new FittingCalculator(document, system);
        var coefficients = new Dictionary<ElementId, Coefficient>();
        var errors = new Dictionary<ElementId, string>();
        foreach(var id in elements) {
            Element element = document.GetElement(id);
            if(Is(element, BuiltInCategory.OST_DuctAccessory)) {
                continue;
            }
            try {
                Coefficient? value = fittings.Calculate(element, GetSpecifiedCoefficient(element));
                if(value is null) {
                    errors.Add(id, "Unsupported");
                } else if(double.IsNaN(value.Value) || double.IsInfinity(value.Value)) {
                    errors.Add(id, "CalculationError");
                } else {
                    coefficients.Add(id, value);
                }
            } catch(Exception exception) when(IsElementCalculationError(exception)) {
                errors.Add(id, "CalculationError");
            }
        }
        WriteCoefficients(document, schema, elements, coefficients, errors, fittings.ForceZero, transactionName);
        // Потери воздуховодов и длины нужно читать из секций после записи КМС.
        system = (MechanicalSystem) document.GetElement(systemId);
        string systemName = system.Name;
        var path = ReadPath(system);
        if(path.Count == 0) {
            throw new ReportException("NoPath");
        }
        double density = UnitUtils.ConvertFromInternalUnits(DuctSettings.GetDuctSettings(document).AirDensity,
            UnitTypeId.KilogramsPerCubicMeter);
        var elementOrder = new CriticalPathElementOrder(document, path, system.SystemType == DuctSystemType.SupplyAir);
        var rows = ReadRows(document, path, elementOrder.GetSections(), density, coefficients, errors,
            new HashSet<ElementId>(fittings.Excluded));
        double total = rows.Sum(row => row.Loss ?? 0);
        var elementLosses = rows.Where(row => row.Loss.HasValue).GroupBy(row => row.ElementIds[0])
            .ToDictionary(groupRows => groupRows.Key, groupRows => groupRows.Sum(row => row.Loss!.Value));
        var reportRows = GroupRows(rows).ToList();
        var pathIds = new HashSet<long>(rows.SelectMany(row => row.ElementIds));
        foreach(var error in errors.OrderBy(item => item.Key.GetIdValue())) {
            if(!pathIds.Contains(error.Key.GetIdValue())) {
                reportRows.Add(FailedRow(document.GetElement(error.Key), error.Value));
            }
        }
        if(group.Assimilate() != TransactionStatus.Committed) {
            throw new ReportException("CalculationError");
        }
        return new CalculationReport(systemName, density, reportRows, total, elementLosses);
    }

    /// <summary>Определяет ошибки чтения геометрии и данных, которые можно отметить у отдельного элемента.</summary>
    private static bool IsElementCalculationError(Exception exception) =>
        exception is InvalidOperationException or ArgumentException or KeyNotFoundException
            or IndexOutOfRangeException or Autodesk.Revit.Exceptions.ApplicationException;

    /// <summary>
    /// Проверяет доступность элементов до изменения параметров в проекте с совместной работой.
    /// </summary>
    /// <param name="document">Активная модель Revit.</param>
    /// <param name="ids">Идентификаторы элементов сети для проверки.</param>
    /// <exception cref="ReportException">Элемент занят другим пользователем или был обновлён либо удалён в центральной модели.</exception>
    private static void EnsureEditable(Document document, IEnumerable<ElementId> ids) {
        if(document.IsWorkshared && ids.Any(id =>
            WorksharingUtils.GetCheckoutStatus(document, id) == CheckoutStatus.OwnedByOtherUser
            || WorksharingUtils.GetModelUpdatesStatus(document, id)
                is ModelUpdatesStatus.UpdatedInCentral or ModelUpdatesStatus.DeletedInCentral)) {
            throw new ReportException("Worksharing");
        }
    }

    /// <summary>
    /// Находит зарегистрированный сервер расчёта потерь по заданному КМС.
    /// </summary>
    /// <returns>Схема хранения коэффициента выбранного сервера.</returns>
    /// <exception cref="ReportException">Требуемый сервер недоступен.</exception>
    private static Schema GetCoefficientSchema() {
        var service = ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices
            .DuctFittingAndAccessoryPressureDropService);
        if(service.GetRegisteredServerIds().Contains(CoefficientServerId)
            && service.GetServer(CoefficientServerId) is IDuctFittingAndAccessoryPressureDropServer server) {
            return server.GetDataSchema();
        }
        throw new ReportException("CoefficientServer");
    }

    /// <summary>
    /// Назначает расчёт по КМС. Сохраняет метод элементов, на которых настроены фиксированные потери.
    /// </summary>
    /// <param name="document">Модель Revit, в которой меняется метод.</param>
    /// <param name="ids">Идентификаторы фитингов, терминалов и арматуры.</param>
    /// <param name="name">Имя транзакции Revit.</param>
    private static void ApplyMethod(Document document, IEnumerable<ElementId> ids, string name) {
        using var transaction = new Transaction(document, name);
        transaction.Start();
        foreach(var id in ids) {
            var parameter = document.GetElement(id).get_Parameter(BuiltInParameter.RBS_DUCT_FITTING_LOSS_METHOD_SERVER_PARAM);
            if(parameter is not null && parameter.AsString() != FixedLossServerId
                && parameter.AsString() != CoefficientServerId.ToString()) {
                parameter.Set(CoefficientServerId.ToString());
            }
        }
        if(transaction.Commit() != TransactionStatus.Committed) {
            throw new ReportException("CalculationError");
        }
    }

    /// <summary>
    /// Записывает КМС фитингов и арматуры в схему сервера расчёта.
    /// </summary>
    /// <param name="document">Модель Revit.</param>
    /// <param name="schema">Схема хранения поля КМС.</param>
    /// <param name="ids">Идентификаторы элементов сети для записи.</param>
    /// <param name="coefficients">Вычисленные КМС по идентификаторам.</param>
    /// <param name="errors">Нерассчитанные элементы, для которых запись пропускается.</param>
    /// <param name="forceZero">Фитинги, у которых нужно очистить прежний КМС записью нуля.</param>
    /// <param name="name">Имя транзакции Revit.</param>
    private void WriteCoefficients(Document document, Schema schema, IEnumerable<ElementId> ids,
        IReadOnlyDictionary<ElementId, Coefficient> coefficients, IReadOnlyDictionary<ElementId, string> errors,
        IReadOnlyCollection<ElementId> forceZero, string name) {
        using var transaction = new Transaction(document, name);
        transaction.Start();
        Field field = schema.GetField("Coefficient");
        foreach(var id in ids) {
            Element element = document.GetElement(id);
            if(errors.ContainsKey(id) || Is(element, BuiltInCategory.OST_DuctTerminal)) {
                continue;
            }
            double value = coefficients.TryGetValue(id, out var coefficient) ? coefficient.Value
                : GetSpecifiedCoefficient(element) ?? 0;
            if((value == 0 && !forceZero.Contains(id)) || element.get_Parameter(BuiltInParameter.RBS_DUCT_FITTING_LOSS_METHOD_SERVER_PARAM)
                ?.AsString() == FixedLossServerId) {
                continue;
            }
            Entity entity = element.GetEntity(schema);
            if(!entity.IsValid()) {
                entity = new Entity(schema);
            }
            entity.Set(field, value.ToString(CultureInfo.InvariantCulture));
            element.SetEntity(entity);
        }
        if(transaction.Commit() != TransactionStatus.Committed) {
            throw new ReportException("CalculationError");
        }
    }

    /// <summary>
    /// Обходит диктующий путь и формирует исходные строки до группировки отчёта.
    /// </summary>
    /// <param name="document">Модель Revit.</param>
    /// <param name="path">Упорядоченные секции после записи КМС.</param>
    /// <param name="orderedSections">Элементы каждой секции в порядке физических подключений.</param>
    /// <param name="density">Плотность воздуха в кг/м³.</param>
    /// <param name="coefficients">Вычисленные КМС и входные параметры ветвей.</param>
    /// <param name="errors">Нерассчитанные элементы и ключи их сообщений.</param>
    /// <param name="excluded">Элементы, исключённые при расчёте объединённого узла.</param>
    /// <returns>Строки по секциям, включая отдельные сегменты одного воздуховода.</returns>
    private List<ReportRow> ReadRows(Document document, IReadOnlyList<MEPSection> path,
        IEnumerable<IReadOnlyList<Element>> orderedSections, double density,
        IReadOnlyDictionary<ElementId, Coefficient> coefficients, IReadOnlyDictionary<ElementId, string> errors,
        ISet<ElementId> excluded) {
        var rows = new List<ReportRow>();
        var seen = new HashSet<ElementId>();
        foreach(var (section, elements) in path.Zip(orderedSections, (section, elements) => (section, elements))) {
            foreach(var element in elements) {
                bool duct = Is(element, BuiltInCategory.OST_DuctCurves);
                if(!duct && !seen.Add(element.Id)) {
                    continue;
                }
                if(errors.TryGetValue(element.Id, out string? error)) {
                    rows.Add(FailedRow(element, error));
                    continue;
                }
                if(excluded.Contains(element.Id)
                    || duct && section.Flow == 0 || element is FamilyInstance family
                    && Is(element, BuiltInCategory.OST_DuctFitting)
                    && family.MEPModel is MechanicalFitting { PartType: PartType.Cap or PartType.Union }) {
                    continue;
                }

                try {
                    coefficients.TryGetValue(element.Id, out var coefficient);
                    rows.Add(ReadRow(document, section, element, density, coefficient));
                } catch(Exception exception) when(IsElementCalculationError(exception)) {
                    rows.Add(FailedRow(element));
                }
            }
        }
        return rows;
    }

    /// <summary>
    /// Строит исходную строку для конкретной пары «секция — элемент».
    /// Расход и площадь ветви из расчёта КМС имеют приоритет над общими данными элемента.
    /// </summary>
    /// <param name="document">Модель Revit для чтения типа элемента.</param>
    /// <param name="section">Секция для чтения расхода, длины и потерь сегмента.</param>
    /// <param name="element">Элемент исходной строки отчёта.</param>
    /// <param name="density">Плотность воздуха в кг/м³.</param>
    /// <param name="calculated">КМС, расход и площадь ветви, если для элемента выполнен отдельный расчёт.</param>
    /// <returns>Строка с исходными величинами, неокруглёнными потерями и детализацией.</returns>
    private ReportRow ReadRow(Document document, MEPSection section, Element element, double density,
        Coefficient? calculated) {
        bool terminal = Is(element, BuiltInCategory.OST_DuctTerminal);
        bool duct = Is(element, BuiltInCategory.OST_DuctCurves) || Is(element, BuiltInCategory.OST_FlexDuctCurves);
        Element type = document.GetElement(element.GetTypeId());
        double area = calculated?.Area ?? (terminal || Is(element, BuiltInCategory.OST_DuctFitting) ? Area(element)
            : ReadArea(element, type));
        double flow = calculated?.Flow ?? (terminal ? TerminalFlow(element) : ConvertFlow(section.Flow));
        if(area <= 0 || double.IsNaN(area) || double.IsInfinity(area)) {
            return FailedRow(element);
        }
        double velocity = AerodynamicFormulas.Velocity(flow, area);
        double? specified = GetSpecifiedCoefficient(element);
        double? coefficient = duct ? null : specified is null or 0 ? calculated?.Value ?? 0 : specified;
        double? fixedLoss = Optional(element.GetParamValueOrDefault<double>(_parameters.VISPressureLoss, double.NaN));
        double? loss = null;
        ElementCalculation pressure;
        if(duct) {
            loss = UnitUtils.ConvertFromInternalUnits(section.GetPressureDrop(element.Id), UnitTypeId.Pascals);
            pressure = new ElementCalculation("ApiLoss", substitution: $"Δp = {loss:G8} Pa",
                variables: [new("Δp", "VariablePressureLoss", loss, "UnitPascal")]);
        } else if(fixedLoss.HasValue && (fixedLoss.Value != 0 || coefficient is null or 0)) {
            loss = fixedLoss.Value;
            pressure = new ElementCalculation("ParameterLoss", substitution: $"Δp = {loss:G8} Pa",
                variables: [new("Δp", "VariablePressureLoss", loss, "UnitPascal")]);
        } else if(terminal && coefficient is null or 0) {
            loss = 10;
            pressure = new ElementCalculation("TerminalLoss");
        } else if(!terminal && !element.InAnyCategory([BuiltInCategory.OST_DuctFitting,
            BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_MechanicalEquipment])) {
            loss = 0;
            pressure = new ElementCalculation("UnsupportedCategoryLoss",
                variables: [new("Δp", "VariablePressureLoss", loss, "UnitPascal")]);
        } else {
            loss = AerodynamicFormulas.PressureLoss(coefficient ?? 0, density, velocity);
            pressure = new ElementCalculation("FormulaLoss", "Δp = ζ × ρ × v² / 2",
                $"Δp = {coefficient:G8} × {density:G8} × {velocity:G8}² / 2 = {loss:G8} Pa",
                variables: [
                    new("ζ", "VariableCoefficient", coefficient),
                    new("ρ", "VariableDensity", density, "UnitDensity"),
                    new("v", "VariableVelocity", velocity, "UnitVelocity"),
                    new("Δp", "VariablePressureLoss", loss, "UnitPascal")
                ]);
        }
        if(loss is not double pressureLoss || double.IsNaN(pressureLoss) || double.IsInfinity(pressureLoss)) {
            return FailedRow(element);
        }
        string suffix = duct ? "" :
            Is(element, BuiltInCategory.OST_DuctFitting) ? calculated?.Suffix ?? "" : NameAddon(element, type);
        var row = new ReportRow(calculated?.NameKey ?? NameKey(element), suffix,
            area: area, flow: flow, velocity: velocity, coefficient: coefficient) {
            Length = ReadLength(section, element.Id),
            Loss = loss
        };
        long elementId = element.Id.GetIdValue();
        row.ElementIds.Add(elementId);
        var velocityStep = new ElementCalculation("Velocity", "v = L / (3600 × F)",
            $"v = {flow:G8} / (3600 × {area:G8}) = {velocity:G8} m/s", variables: [
                new("L", "VariableAirflow", flow, "UnitAirflow"),
                new("F", "VariableArea", area, "UnitArea"),
                new("3600", "VariableFlowConversion", unitKey: "UnitTimeConversion"),
                new("v", "VariableVelocity", velocity, "UnitVelocity")
            ]);
        ElementCalculation? specifiedStep = null;
        if(!duct && specified is double parameter && parameter != 0) {
            specifiedStep = new ElementCalculation("SpecifiedCoefficient", substitution: $"ζ = {parameter:G8}",
                variables: [new("ζ", "VariableCoefficient", parameter)]);
        }
        row.Details.Add(elementId, new ElementReportDetails(pressure, velocityStep,
            !duct ? calculated?.Calculation : null, specifiedStep, row.Coefficient));
        return row;
    }

    /// <summary>
    /// Создаёт диагностическую строку при ошибке расчёта элемента.
    /// </summary>
    /// <param name="element">Нерассчитанный элемент.</param>
    /// <param name="error">Ключ сообщения о причине пропуска.</param>
    /// <returns>Строка с идентификатором и сообщением, без расчётных величин.</returns>
    private static ReportRow FailedRow(Element element, string error = "CalculationError") {
        long id = element.Id.GetIdValue();
        var row = new ReportRow(NameKey(element));
        row.ElementIds.Add(id);
        row.Details.Add(id, new ElementReportDetails(new ElementCalculation(error)));
        return row;
    }

    /// <summary>
    /// Ищет живое сечение в параметрах экземпляра и типа, затем вычисляет его по коннекторам.
    /// </summary>
    /// <param name="element">Экземпляр элемента сети.</param>
    /// <param name="type">Тип элемента.</param>
    /// <returns>Живое сечение в м².</returns>
    private double ReadArea(Element element, Element type) {
        double area = element.GetParamValueOrDefault<double>(_parameters.VISCrossSection, 0);
        if(area == 0 && type is not null) {
            area = type.GetParamValueOrDefault<double>(_parameters.VISCrossSection, 0);
        }
        return area == 0 ? Area(element) : area;
    }

    /// <summary>
    /// Читает заданный в модели КМС.
    /// </summary>
    /// <param name="element">Элемент с общим параметром местного сопротивления.</param>
    /// <returns>Значение параметра, включая ноль, или null при отсутствии.</returns>
    private double? GetSpecifiedCoefficient(Element element) =>
        Optional(element.GetParamValueOrDefault<double>(_parameters.VISLocalResistanceCoef, double.NaN));

    /// <summary>
    /// Преобразует служебное значение отсутствующего параметра.
    /// </summary>
    /// <param name="value">Число из Revit или NaN для отсутствующего параметра.</param>
    /// <returns>Исходное число или null.</returns>
    private static double? Optional(double value) => double.IsNaN(value) ? null : value;

    /// <summary>
    /// Читает длину сегмента элемента внутри указанной секции.
    /// </summary>
    /// <param name="section">Расчётная секция Revit.</param>
    /// <param name="id">Идентификатор элемента секции.</param>
    /// <returns>Длина сегмента в метрах или null, если Revit не предоставил длину.</returns>
    private static double? ReadLength(MEPSection section, ElementId id) {
        try {
            return UnitUtils.ConvertFromInternalUnits(section.GetSegmentLength(id), UnitTypeId.Meters);
        } catch(Autodesk.Revit.Exceptions.ApplicationException) {
            return null;
        }
    }

    /// <summary>
    /// Определяет ключ локализованного названия по категории Revit.
    /// </summary>
    /// <param name="element">Элемент сети.</param>
    /// <returns>Ключ названия для строки отчёта.</returns>
    private static string NameKey(Element element) {
        if(Is(element, BuiltInCategory.OST_DuctCurves)) { return "Duct"; }
        if(Is(element, BuiltInCategory.OST_FlexDuctCurves)) { return "FlexDuct"; }
        if(Is(element, BuiltInCategory.OST_DuctTerminal)) { return "Terminal"; }
        if(Is(element, BuiltInCategory.OST_DuctAccessory)) { return "Accessory"; }
        return Is(element, BuiltInCategory.OST_MechanicalEquipment) ? "Equipment" : "Fitting";
    }

    /// <summary>
    /// Подбирает уточнение к названию элемента из краткого наименования или марки.
    /// </summary>
    /// <param name="element">Экземпляр элемента.</param>
    /// <param name="type">Тип элемента, если он доступен.</param>
    /// <returns>Первое непустое значение по приоритету параметров или пустая строка.</returns>
    private static string NameAddon(Element element, Element type) {
        const string name = "ADSK_Наименование краткое";
        const string mark = "ADSK_Марка";
        return new[] { element.LookupParameter(name)?.AsString(), type?.LookupParameter(name)?.AsString(),
            element.LookupParameter(mark)?.AsString(), type?.LookupParameter(mark)?.AsString() }
            .FirstOrDefault(value => !string.IsNullOrEmpty(value)) ?? "";
    }

    /// <summary>Группирует соседние строки, сохраняя порядок подключений на диктующем пути.</summary>
    /// <param name="rows">Исходные строки в порядке пути. При группировке их данные изменяются.</param>
    /// <returns>Строки по последовательным участкам с накопленными потерями.</returns>
    internal static IReadOnlyList<ReportRow> GroupRows(IEnumerable<ReportRow> rows) {
        var result = new List<ReportRow>();
        var pending = new List<ReportRow>();
        int section = 0;
        int representativeFlow = 0;
        double cumulative = 0;
        foreach(var row in rows) {
            if(row.Loss is not double loss) {
                pending.Add(row);
                continue;
            }
            int flow = (int) (row.Flow ?? 0);
            if(section == 0 || Math.Abs(representativeFlow - flow) > 5) {
                section++;
                representativeFlow = flow;
            }
            AddFailedRows(result, pending, section);
            row.Section = section;
            cumulative += loss;
            row.Cumulative = cumulative;
            if(result.LastOrDefault() is { } previous && CanMerge(previous, row)) {
                previous.Length += row.Length;
                previous.Loss += loss;
                previous.Cumulative = cumulative;
                previous.ElementIds.AddRange(row.ElementIds);
                foreach(var detail in row.Details) {
                    previous.Details.Add(detail.Key, detail.Value);
                }
            } else {
                result.Add(row);
            }
        }
        AddFailedRows(result, pending, Math.Max(section, 1));
        return result;
    }

    /// <summary>Сохраняет пропуски на их месте по пути и привязывает их к соседнему расчётному участку.</summary>
    private static void AddFailedRows(List<ReportRow> result, List<ReportRow> pending, int section) {
        foreach(var row in pending) {
            row.Section = section;
            result.Add(row);
        }
        pending.Clear();
    }

    /// <summary>Разрешает объединять только соседние расчётные строки воздуховодов одного сечения.</summary>
    private static bool CanMerge(ReportRow previous, ReportRow current) =>
        previous.Section == current.Section && previous.NameKey == "Duct" && current.NameKey == "Duct"
        && previous.Loss.HasValue && previous.Length.HasValue && current.Length.HasValue
        && previous.Area is double previousArea && current.Area is double currentArea
        && Math.Round(previousArea, 3, MidpointRounding.AwayFromZero)
            == Math.Round(currentArea, 3, MidpointRounding.AwayFromZero)
        && !previous.ElementIds.Intersect(current.ElementIds).Any();
}

/// <summary>Ошибка, которую отчёт выводит через словарь локализации.</summary>
/// <param name="resourceKey">Ключ диагностического сообщения.</param>
internal sealed class ReportException(string resourceKey) : Exception(resourceKey) {
    public string ResourceKey { get; } = resourceKey;
}

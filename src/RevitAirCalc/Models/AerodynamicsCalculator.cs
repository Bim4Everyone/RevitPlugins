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
    /// При частичном расчёте возвращает отчёт и откатывает изменения модели.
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
            } catch(InvalidOperationException) {
                errors.Add(id, "CalculationError");
            } catch(Autodesk.Revit.Exceptions.ApplicationException) {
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
        var rows = ReadRows(document, path, density, coefficients, errors, new HashSet<ElementId>(fittings.Excluded));
        double total = rows.OrderBy(row => (int) (row.Flow ?? 0)).Sum(row => row.Loss ?? 0);
        // Частичный отчёт содержит диагностические данные, а изменения метода и КМС откатываются.
        if(errors.Count == 0 && rows.All(row => row.Loss.HasValue)) {
            if(group.Assimilate() != TransactionStatus.Committed) {
                throw new ReportException("CalculationError");
            }
        } else {
            if(group.RollBack() != TransactionStatus.RolledBack) {
                throw new ReportException("CalculationError");
            }
        }
        return new CalculationReport(systemName, density, GroupRows(rows), total, errors.Count);
    }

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
    /// <param name="density">Плотность воздуха в кг/м³.</param>
    /// <param name="coefficients">Вычисленные КМС и входные параметры ветвей.</param>
    /// <param name="errors">Нерассчитанные элементы и ключи их сообщений.</param>
    /// <param name="excluded">Элементы, исключённые при расчёте объединённого узла.</param>
    /// <returns>Строки по секциям, включая отдельные сегменты одного воздуховода.</returns>
    private List<ReportRow> ReadRows(Document document, IReadOnlyList<MEPSection> path, double density,
        IReadOnlyDictionary<ElementId, Coefficient> coefficients, IReadOnlyDictionary<ElementId, string> errors,
        ISet<ElementId> excluded) {
        var rows = new List<ReportRow>();
        var seen = new HashSet<ElementId>();
        foreach(var section in path) {
            var elements = section.GetElementIds().Select(document.GetElement).OrderBy(ReportRank)
                .ThenBy(element => element.UniqueId, StringComparer.Ordinal);
            foreach(var element in elements) {
                bool duct = Is(element, BuiltInCategory.OST_DuctCurves);
                if(!duct && !seen.Add(element.Id)) {
                    continue;
                }
                if(!errors.ContainsKey(element.Id) && excluded.Contains(element.Id)
                    || duct && section.Flow == 0 || element is FamilyInstance family
                    && Is(element, BuiltInCategory.OST_DuctFitting)
                    && family.MEPModel is MechanicalFitting { PartType: PartType.Cap or PartType.Union }) {
                    continue;
                }

                try {
                    coefficients.TryGetValue(element.Id, out var coefficient);
                    errors.TryGetValue(element.Id, out var error);
                    rows.Add(ReadRow(document, section, element, density, coefficient, error));
                } catch(InvalidOperationException) {
                    rows.Add(FailedRow(section, element));
                } catch(Autodesk.Revit.Exceptions.ApplicationException) {
                    rows.Add(FailedRow(section, element));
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
    /// <param name="error">Ключ сообщения об ошибке КМС или null.</param>
    /// <returns>Строка с исходными величинами, неокруглёнными потерями и детализацией.</returns>
    private ReportRow ReadRow(Document document, MEPSection section, Element element, double density,
        Coefficient? calculated, string? error) {
        bool terminal = Is(element, BuiltInCategory.OST_DuctTerminal);
        bool duct = Is(element, BuiltInCategory.OST_DuctCurves) || Is(element, BuiltInCategory.OST_FlexDuctCurves);
        Element type = document.GetElement(element.GetTypeId());
        double area = calculated?.Area ?? (terminal || Is(element, BuiltInCategory.OST_DuctFitting) ? Area(element)
            : ReadArea(element, type));
        double flow = calculated?.Flow ?? (terminal ? TerminalFlow(element) : ConvertFlow(section.Flow));
        if(area <= 0) {
            return FailedRow(section, element);
        }
        double velocity = AerodynamicFormulas.Velocity(flow, area);
        double? specified = GetSpecifiedCoefficient(element);
        double? coefficient = duct ? null : specified is null or 0 ? calculated?.Value ?? 0 : specified;
        double? fixedLoss = Optional(element.GetParamValueOrDefault<double>(_parameters.VISPressureLoss, double.NaN));
        double? loss = null;
        ElementCalculation detail;
        if(error is not null) {
            detail = new ElementCalculation(error);
        } else if(duct) {
            loss = UnitUtils.ConvertFromInternalUnits(section.GetPressureDrop(element.Id), UnitTypeId.Pascals);
            detail = new ElementCalculation("ApiLoss");
        } else if(fixedLoss.HasValue && (fixedLoss.Value != 0 || coefficient is null or 0)) {
            loss = fixedLoss.Value;
            detail = new ElementCalculation("ParameterLoss");
        } else if(terminal && coefficient is null or 0) {
            loss = 10;
            detail = new ElementCalculation("TerminalLoss");
        } else {
            loss = AerodynamicFormulas.PressureLoss(coefficient ?? 0, density, velocity);
            string substitution = FormattableString.Invariant(
                $"v = {flow:G8} / (3600 × {area:G8}) = {velocity:G8}\nΔp = {coefficient:G8} × {density:G8} × {velocity:G8}² / 2 = {loss:G8}");
            detail = new ElementCalculation("FormulaLoss", "v = L / (3600 × F)\nΔp = ζ × ρ × v² / 2",
                calculated?.Inputs is string inputs ? inputs + Environment.NewLine + substitution : substitution);
        }
        string suffix = Is(element, BuiltInCategory.OST_DuctFitting) ? calculated?.Suffix ?? "" : NameAddon(element, type);
        var row = new ReportRow(calculated?.NameKey ?? NameKey(element), suffix,
            area: area, flow: flow, velocity: velocity, coefficient: error is null ? coefficient : null) {
            Length = ReadLength(section, element.Id),
            Loss = loss
        };
        long elementId = element.Id.GetIdValue();
        row.ElementIds.Add(elementId);
        row.Details.Add(elementId, detail);
        return row;
    }

    /// <summary>
    /// Создаёт диагностическую строку при ошибке расчёта элемента.
    /// </summary>
    /// <param name="section">Секция, в которой обнаружена ошибка.</param>
    /// <param name="element">Нерассчитанный элемент.</param>
    /// <returns>Строка с расходом секции, идентификатором элемента и пустыми потерями.</returns>
    private static ReportRow FailedRow(MEPSection section, Element element) {
        long id = element.Id.GetIdValue();
        var row = new ReportRow(NameKey(element), flow: ConvertFlow(section.Flow));
        row.ElementIds.Add(id);
        row.Details.Add(id, new ElementCalculation("CalculationError"));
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
    /// Определяет порядок категорий в секции отчёта.
    /// </summary>
    /// <param name="element">Элемент секции.</param>
    /// <returns>Приоритет от терминалов и воздуховодов к фитингам и остальным элементам.</returns>
    private static int ReportRank(Element element) => NameKey(element) switch {
        "Terminal" => 0, "FlexDuct" => 1, "Duct" => 2, "Fitting" => 3, _ => 4
    };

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

    /// <summary>
    /// Создаёт участки отчёта по расходу и объединяет воздуховоды одного участка по округлённой площади.
    /// </summary>
    /// <remarks>
    /// Участок принимает строки с отклонением целой части расхода не более 5 м³/ч от первой строки.
    /// Нарастающие потери вычисляются по исходным строкам. У объединённой строки длины и потери
    /// складываются, нарастающий итог берётся по максимуму, а список идентификаторов сохраняет порядок.
    /// </remarks>
    /// <param name="rows">Исходные строки в порядке обхода диктующего пути. При группировке их данные изменяются.</param>
    /// <returns>Упорядоченные строки отчёта с участками, объединёнными воздуховодами и накопленными потерями.</returns>
    internal static IReadOnlyList<ReportRow> GroupRows(IEnumerable<ReportRow> rows) {
        var representatives = new List<int>();
        var result = new List<ReportRow>();
        var ducts = new Dictionary<(int Section, double Area), ReportRow>();
        double cumulative = 0;
        foreach(var row in rows.OrderBy(row => (int) (row.Flow ?? 0))) {
            int flow = (int) (row.Flow ?? 0);
            int group = representatives.FindIndex(value => Math.Abs(value - flow) <= 5);
            if(group < 0) {
                group = representatives.Count;
                representatives.Add(flow);
            }
            row.Section = group + 1;
            if(row.Loss.HasValue) {
                cumulative += row.Loss.Value;
                row.Cumulative = cumulative;
            }
            if(row.NameKey == "Duct" && row.Area is double area && row.Length.HasValue && row.Loss.HasValue) {
                var key = (row.Section, Math.Round(area, 3, MidpointRounding.AwayFromZero));
                if(ducts.TryGetValue(key, out var first)) {
                    first.Length += row.Length;
                    first.Loss += row.Loss;
                    first.Cumulative = Math.Max(first.Cumulative!.Value, row.Cumulative!.Value);
                    first.ElementIds.AddRange(row.ElementIds);
                    foreach(var detail in row.Details) {
                        first.Details[detail.Key] = detail.Value;
                    }
                    continue;
                }
                ducts.Add(key, row);
            }
            result.Add(row);
        }
        return result;
    }
}

/// <summary>Ошибка, которую отчёт выводит через словарь локализации.</summary>
/// <param name="resourceKey">Ключ диагностического сообщения.</param>
internal sealed class ReportException(string resourceKey) : Exception(resourceKey) {
    public string ResourceKey { get; } = resourceKey;
}

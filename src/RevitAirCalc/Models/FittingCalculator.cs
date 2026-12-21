using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;

using dosymep.Revit;

namespace RevitAirCalc.Models;

/// <summary>
/// Готовит исходные данные КМС для фитингов, врезок и терминалов одной вентиляционной системы.
/// </summary>
/// <remarks>
/// Экземпляр относится к состоянию сети после установки метода потерь.
/// Расходы по секциям, позиции элементов и баланс магистралей хранятся только в пределах этого расчёта.
/// </remarks>
/// <param name="document">Документ, из которого читаются типы элементов и соседние элементы сети.</param>
/// <param name="system">Система после установки метода потерь.</param>
internal sealed class FittingCalculator(Document document, MechanicalSystem system) {
    private readonly bool _supply = system.SystemType == DuctSystemType.SupplyAir;
    private readonly IReadOnlyList<MEPSection> _path = ReadPath(system);
    private readonly Dictionary<ElementId, int> _positions = ReadPositions(ReadPath(system));
    private readonly Dictionary<ElementId, double> _sectionFlows = ReadSectionFlows(system);
    private readonly Dictionary<ElementId, Dictionary<ElementId, (double Common, double Pass)>> _tapFlows = [];
    private readonly HashSet<ElementId> _excluded = [];
    private readonly HashSet<ElementId> _forceZero = [];

    /// <summary>Элементы, чьи потери уже учтены при расчёте общего узла или исключены как прямое соединение.</summary>
    public IReadOnlyCollection<ElementId> Excluded => _excluded;

    /// <summary>Элементы, у которых требуется явно обнулить ранее записанный КМС.</summary>
    public IReadOnlyCollection<ElementId> ForceZero => _forceZero;

    /// <summary>Хранит результат расчёта КМС и данные для строки отчёта.</summary>
    /// <param name="value">Безразмерный КМС.</param>
    /// <param name="nameKey">Ключ наименования расчётного случая.</param>
    /// <param name="suffix">Геометрические размеры и угол для наименования.</param>
    /// <param name="area">Площадь выбранного прохода или ответвления в м², если она заменяет площадь элемента.</param>
    /// <param name="flow">Расход выбранного прохода или ответвления в м³/ч, если он заменяет расход элемента.</param>
    /// <param name="calculation">Формула или табличный подбор КМС для детализации расчёта.</param>
    internal sealed class Coefficient(double value, string nameKey, string suffix = "", double? area = null,
        double? flow = null, ElementCalculation? calculation = null) {
        public double Value { get; } = value;
        public string NameKey { get; } = nameKey;
        public string Suffix { get; } = suffix;
        public double? Area { get; } = area;
        public double? Flow { get; } = flow;
        public ElementCalculation? Calculation { get; } = calculation;
    }

    /// <summary>Читает порядок секций диктующего пути Revit. Для притока разворачивает его.</summary>
    /// <param name="mechanicalSystem">Система в актуальном состоянии расчёта Revit.</param>
    /// <returns>Секции диктующего пути в порядке расчёта.</returns>
    public static IReadOnlyList<MEPSection> ReadPath(MechanicalSystem mechanicalSystem) {
        var numbers = mechanicalSystem.GetCriticalPathSectionNumbers().ToArray();
        if(mechanicalSystem.SystemType == DuctSystemType.SupplyAir) {
            Array.Reverse(numbers);
        }
        return numbers.Select(mechanicalSystem.GetSectionByNumber).ToArray();
    }

    /// <summary>
    /// Получает HVAC-коннекторы, упорядоченные по координатам и номеру. Для обычного воздуховода исключает коннекторы врезок.
    /// </summary>
    /// <param name="element">Воздуховод или экземпляр семейства.</param>
    /// <returns>Стабильно упорядоченный список коннекторов. Для неподдерживаемого элемента список пуст.</returns>
    public static Connector[] Connectors(Element element) {
        ConnectorSet? connectors = element switch {
            MEPCurve curve => curve.ConnectorManager.Connectors,
            FamilyInstance family => family.MEPModel?.ConnectorManager?.Connectors,
            _ => null
        };
        return connectors?.Cast<Connector>().Where(connector => connector.Domain == Domain.DomainHvac
                && (!Is(element, BuiltInCategory.OST_DuctCurves) || connector.ConnectorType != ConnectorType.Curve))
            .OrderBy(connector => connector.Origin.X).ThenBy(connector => connector.Origin.Y)
            .ThenBy(connector => connector.Origin.Z).ThenBy(connector => connector.Id).ToArray() ?? [];
    }

    /// <summary>
    /// Сравнивает категорию элемента с категорией Revit.
    /// </summary>
    /// <param name="element">Проверяемый элемент.</param>
    /// <param name="category">Встроенная категория Revit.</param>
    /// <returns>Признак совпадения категорий.</returns>
    public static bool Is(Element element, BuiltInCategory category) => element.Category?.IsId(category) == true;
    /// <summary>
    /// Переводит расход из единиц Revit.
    /// </summary>
    /// <param name="value">Расход во внутренних единицах Revit.</param>
    /// <returns>Расход в м³/ч.</returns>
    public static double ConvertFlow(double value) => UnitUtils.ConvertFromInternalUnits(value, UnitTypeId.CubicMetersPerHour);
    /// <summary>
    /// Читает заданный расход воздухораспределителя.
    /// </summary>
    /// <param name="element">Воздухораспределитель.</param>
    /// <returns>Расход терминала в м³/ч.</returns>
    public static double TerminalFlow(Element element) =>
        ConvertFlow(element.GetParamValueOrDefault<double>(BuiltInParameter.RBS_DUCT_FLOW_PARAM));
    /// <summary>
    /// Определяет живое сечение по минимальной площади среди расчётных коннекторов.
    /// </summary>
    /// <param name="element">Элемент с HVAC-коннекторами.</param>
    /// <returns>Минимальная площадь в м².</returns>
    public static double Area(Element element) => Connectors(element).Min(Area);

    /// <summary>
    /// Выбирает расчёт по категории, типу фитинга и роли элемента в сети.
    /// </summary>
    /// <param name="element">Фитинг или воздухораспределитель.</param>
    /// <param name="specified">КМС, заданный параметром модели, если он доступен.</param>
    /// <returns>КМС и параметры отчётной строки или null для неподдерживаемой конфигурации врезки.</returns>
    public Coefficient? Calculate(Element element, double? specified) {
        if(Is(element, BuiltInCategory.OST_DuctTerminal)) {
            return CalculateTerminal(element, specified ?? 0);
        }
        var fitting = (FamilyInstance) element;
        return (fitting.MEPModel as MechanicalFitting)?.PartType switch {
            PartType.Elbow => CalculateElbow(fitting),
            PartType.Transition => CalculateTransition(fitting),
            PartType.Tee => CalculateJunction(fitting, false),
            PartType.Cross => CalculateJunction(fitting, true),
            PartType.TapAdjustable => CalculateTap(fitting),
            _ => new Coefficient(0, "Fitting")
        };
    }

    /// <summary>
    /// Выбирает схему врезки по её связям, положению соседних ветвей на диктующем пути и расходу прохода.
    /// Сначала проверяет коллектор и парные врезки, затем рассчитывает одиночную врезку.
    /// </summary>
    /// <param name="tap">Регулируемая врезка с определяемыми входом и выходом.</param>
    /// <returns>КМС с уточнёнными расходом и площадью там, где они нужны для отчёта. Для неподдерживаемой конфигурации возвращается null.</returns>
    private Coefficient? CalculateTap(FamilyInstance tap) {
        var connectors = Connectors(tap);
        var (inlet, outlet) = InputOutput(connectors);
        foreach(var port in new[] { inlet, outlet }) {
            if(ConnectedOwner(port) is Duct collector && ReadCollectorJoint(tap, collector) is { } joint) {
                return joint;
            }
        }
        var mainPort = _supply ? inlet : outlet;
        Element duct = ConnectedOwner(mainPort) ?? throw new InvalidOperationException();
        Element branch = ConnectedOwner(_supply ? outlet : inlet) ?? throw new InvalidOperationException();
        if(duct is not Duct main || main.Location is not LocationCurve location) {
            return null;
        }
        Connector[] ductConnectors = Connectors(main);
        var ends = new[] { 0, 1 }.Select(index => ductConnectors
            .OrderBy(connector => connector.Origin.DistanceTo(location.Curve.GetEndPoint(index))).First()).ToArray();
        if(ends[0].Id == ends[1].Id) {
            throw new InvalidOperationException();
        }

        var axis = ends[1].Origin - ends[0].Origin;
        var all = main.ConnectorManager.Connectors.Cast<Connector>().ToArray();
        bool capped = IsCapped(ends, all);
        Element? partner = ductConnectors.Length == 2
            ? all.Where(connector => !HasReference(connector, tap.Id)
                && IsPerpendicular(connector.Origin - mainPort.Origin, axis))
                .Select(connector => connector.AllRefs.Cast<Connector>().LastOrDefault()?.Owner)
                .FirstOrDefault(owner => owner is not null && (!capped || !IsTap(owner) || !IsFlowSource(owner, main)))
            : null;
        if(capped && partner is not null && !IsTap(partner) && !Is(partner, BuiltInCategory.OST_DuctTerminal)) {
            return null;
        }
        if(partner is not null && IsTap(partner) && !capped
            && ReadSideToSideElbow(tap, partner, main, ends, all) is { } elbow) {
            return elbow;
        }
        var flow = GetTapFlows(tap, main, ends, all, capped);
        if(partner is not null) {
            return CalculateTapPair(tap, partner, main, branch, flow, ends, all, capped);
        }

        double commonArea = Area(main);
        double branchArea = Area(inlet);
        if(flow.Pass <= 0.01) {
            double secondaryArea = Area(branch);
            if(secondaryArea != commonArea) {
                double ratio = secondaryArea / commonArea;
                double squared = ratio * ratio;
                double value = _supply ? 0.4 + 0.7 * squared : squared + 0.7 * squared;
                return new Coefficient(value, "TransitionElbow", Sizes([DuctInlet(main), DuctInlet(branch)]),
                    calculation: CoefficientDetails.TransitionElbow(secondaryArea, commonArea, _supply, value));
            }
            return Elbow(connectors[0], 90, 150);
        }
        double branchFlow = capped ? PortFlow(tap, main) : MaxFlow(branch);
        bool onPass = _positions.TryGetValue(main.Id, out int mainPosition)
            ? !_positions.TryGetValue(branch.Id, out int branchPosition) || mainPosition <= branchPosition
            : !_positions.ContainsKey(branch.Id) && branchFlow <= flow.Pass;
        JunctionCase kind = SelectJunctionCase(_supply, onPass, ductConnectors[0].Shape == ConnectorProfileType.Rectangular);
        double areaRatio = branchArea / commonArea;
        double flowRatio = branchFlow / flow.Common;
        double junctionValue = AerodynamicFormulas.Junction(kind, 1, areaRatio, flowRatio);
        return new Coefficient(junctionValue, $"Tee{kind}",
            Sizes([connectors[0], ductConnectors[0], ductConnectors[0]]), onPass ? commonArea : branchArea,
            onPass ? flow.Pass : branchFlow,
            CoefficientDetails.Junction($"Tee{kind}", kind, 1, areaRatio, flowRatio, junctionValue));
    }

    /// <summary>
    /// Распознаёт пару боковых врезок как колено, если торцевой расход близок к нулю, есть один источник, ветви перпендикулярны и их расходы согласованы.
    /// </summary>
    /// <param name="tap">Врезка, для которой строится строка.</param>
    /// <param name="partner">Парная врезка.</param>
    /// <param name="duct">Соединяющий воздуховод.</param>
    /// <param name="ends">Два торцевых коннектора.</param>
    /// <param name="all">Все коннекторы соединяющего воздуховода.</param>
    /// <returns>КМС общего колена или null, если пара относится к другой расчётной схеме.</returns>
    private Coefficient? ReadSideToSideElbow(Element tap, Element partner, Duct duct, Connector[] ends,
        Connector[] all) {
        if(ends.Any(end => Math.Abs(ConvertFlow(end.Flow)) > 0.01)) {
            return null;
        }
        var side = SideTaps(duct, ends, all);
        if(side.Length != 2 || side.Any(element => !IsTap(element))
            || !side.Any(element => element.Id == tap.Id) || !side.Any(element => element.Id == partner.Id)) {
            return null;
        }
        var sources = side.Where(element => IsFlowSource(element, duct)).ToArray();
        if(sources.Length != 1) {
            return null;
        }
        Element source = sources[0];
        Element sink = side.First(element => element.Id != source.Id);
        Connector sourcePort = Port(source, duct);
        Connector sinkPort = Port(sink, duct);
        XYZ from = ExternalDirection(source, sourcePort);
        XYZ to = ExternalDirection(sink, sinkPort);
        if(from.GetLength() <= 1e-9 || to.GetLength() <= 1e-9 || !IsPerpendicular(from, to)) {
            return null;
        }
        Element sourceBranch = ConnectedOwner(Connectors(source).First(connector => connector.Id != sourcePort.Id))
            ?? throw new InvalidOperationException();
        Element sinkBranch = ConnectedOwner(Connectors(sink).First(connector => connector.Id != sinkPort.Id))
            ?? throw new InvalidOperationException();
        double flow = _sectionFlows.TryGetValue(sourceBranch.Id, out double upstream) ? upstream : MaxFlow(source);
        double sinkFlow = _sectionFlows.TryGetValue(sinkBranch.Id, out double downstream) ? downstream : MaxFlow(sink);
        if(flow <= 0 || Math.Abs(flow - sinkFlow) > Math.Max(1, flow * 0.005)) {
            return null;
        }
        if(_excluded.Contains(tap.Id)) {
            return new Coefficient(0, "Fitting");
        }
        var result = ElbowBetweenBranches(sourceBranch, sinkBranch, Connectors(sink)[0], 90);
        if(IsFinite(result.Value)) {
            _excluded.Add(partner.Id);
        }
        return result;
    }

    /// <summary>
    /// Читает баланс врезки из расчёта магистрали. Для торцевой врезки берёт расход торца и нулевой проходной расход.
    /// </summary>
    /// <param name="tap">Врезка или терминал, подключённые к магистрали.</param>
    /// <param name="duct">Магистральный воздуховод.</param>
    /// <param name="ends">Торцевые коннекторы.</param>
    /// <param name="all">Все коннекторы воздуховода, включая боковые.</param>
    /// <param name="capped">Признак магистрали с заглушками.</param>
    /// <param name="additionalBranch">Партнёр, который учитывается только в балансе этой пары.</param>
    /// <returns>Общий и проходной расходы в м³/ч.</returns>
    private (double Common, double Pass) GetTapFlows(Element tap, Duct duct, Connector[] ends, Connector[] all,
        bool capped, Element? additionalBranch = null) {
        Dictionary<ElementId, (double Common, double Pass)> flows;
        if(additionalBranch is not null) {
            flows = ReadTapFlows(duct, ends, all, capped, additionalBranch);
        } else if(_tapFlows.TryGetValue(duct.Id, out var cached)) {
            flows = cached;
        } else {
            flows = ReadTapFlows(duct, ends, all, capped);
            _tapFlows.Add(duct.Id, flows);
        }
        if(flows.TryGetValue(tap.Id, out var flow)) {
            return flow;
        }
        var end = ends.First(connector => HasReference(connector, tap.Id));
        return (ConvertFlow(end.Flow), 0);
    }

    /// <summary>
    /// Считает пару врезок как общий узел. При малом расходе прохода применяется формула двойного тройника,
    /// в остальных случаях — формула крестовины. Для общей строки выбирается ветвь на диктующем пути
    /// или более расходная ветвь, если обе находятся вне пути.
    /// </summary>
    /// <param name="tap">Врезка, для которой рассчитывается общий узел.</param>
    /// <param name="partner">Элемент, найденный напротив врезки по геометрии подключений.</param>
    /// <param name="duct">Общая магистраль пары.</param>
    /// <param name="branch">Элемент ответвления первой врезки.</param>
    /// <param name="flow">Общий и проходной расходы магистрали в м³/ч.</param>
    /// <param name="ends">Торцевые коннекторы магистрали.</param>
    /// <param name="all">Все коннекторы магистрали.</param>
    /// <param name="capped">Признак заглушённой магистрали.</param>
    /// <returns>КМС пары и расход и площадь выбранного прохода или ответвления.</returns>
    private Coefficient CalculateTapPair(FamilyInstance tap, Element partner, Duct duct, Element branch,
        (double Common, double Pass) flow, Connector[] ends, Connector[] all, bool capped) {
        var (inlet, _) = InputOutput(Connectors(tap));
        bool partnerIsTap = IsTap(partner);
        bool partnerIsTerminal = Is(partner, BuiltInCategory.OST_DuctTerminal);
        var (otherInlet, otherOutlet) = InputOutput(partner);
        Element otherBranch = partnerIsTerminal ? partner
            : ConnectedOwner(_supply ? otherOutlet : otherInlet) ?? throw new InvalidOperationException();
        double otherPass = partnerIsTap ? GetTapFlows(partner, duct, ends, all, capped).Pass : double.PositiveInfinity;
        bool doubleTee = flow.Pass <= 0.01 || otherPass <= 0.01;
        if(!doubleTee && !partnerIsTap && !partnerIsTerminal) {
            // Как в pyRevit, для крестовины явно включаем найденного партнёра в баланс станции.
            flow = GetTapFlows(tap, duct, ends, all, capped, partner);
        }
        bool useSeparationOrMerger = doubleTee || flow.Pass <= 0.01;
        int firstPosition = Position(branch);
        int secondPosition = Position(otherBranch);
        int ductPosition = Position(duct);
        double firstFlow = capped ? PortFlow(tap, duct) : MaxFlow(branch);
        double secondFlow = capped ? PortFlow(partner, duct) : MaxFlow(otherBranch);
        bool first = firstPosition < int.MaxValue && firstPosition <= secondPosition
            || secondPosition == int.MaxValue && firstFlow > secondFlow;
        double branchFlow = first ? firstFlow : secondFlow;
        double branchArea = Area(first ? inlet : otherInlet);
        double commonArea = Area(duct);
        bool onPass = !useSeparationOrMerger && (ductPosition < int.MaxValue
            ? ductPosition <= Math.Min(firstPosition, secondPosition)
            : Math.Min(firstPosition, secondPosition) == int.MaxValue
                && Math.Max(firstFlow, secondFlow) <= flow.Pass);
        JunctionCase kind = useSeparationOrMerger
            ? _supply ? JunctionCase.SupplySeparation : JunctionCase.ExhaustMerger
            : SelectJunctionCase(_supply, onPass, Connectors(duct)[0].Shape == ConnectorProfileType.Rectangular);
        var sizes = new List<Connector> { Connectors(tap)[0], Connectors(partner)[0], Connectors(duct)[0] };
        if(!doubleTee) {
            sizes.Add(Connectors(duct)[0]);
        }
        double areaRatio = branchArea / commonArea;
        double flowRatio = branchFlow / flow.Common;
        double value = AerodynamicFormulas.Junction(kind, 1, areaRatio, flowRatio);
        string key = useSeparationOrMerger ? $"Tee{kind}" : $"Cross{kind}";
        var result = new Coefficient(value, key, Sizes(sizes),
            onPass ? commonArea : branchArea, onPass ? flow.Pass : branchFlow,
            CoefficientDetails.Junction(key, kind, 1, areaRatio, flowRatio, value));
        if(IsFinite(value) && !_excluded.Contains(tap.Id)) {
            _excluded.Add(partner.Id);
        }
        return result;
    }

    /// <summary>
    /// Находит вход и встречный выход заглушённого коллектора по направлению и перекрытию проекций портов.
    /// Прямое соединение с боковыми ответвлениями рассчитывается как крестовина, угловое как колено.
    /// </summary>
    /// <param name="tap">Входная или выходная врезка коллектора.</param>
    /// <param name="duct">Проверяемый воздуховод.</param>
    /// <returns>КМС общего узла коллектора или null, если для врезки должна применяться другая схема.</returns>
    private Coefficient? ReadCollectorJoint(Element tap, Duct duct) {
        if(duct.Location is not LocationCurve location) {
            return null;
        }
        var all = duct.ConnectorManager.Connectors.Cast<Connector>().ToArray();
        var ends = new[] { 0, 1 }.Select(index => all
            .OrderBy(connector => connector.Origin.DistanceTo(location.Curve.GetEndPoint(index))).First()).ToArray();
        if(!IsCapped(ends, all)) {
            return null;
        }
        var taps = SideTaps(duct, ends, all);
        var sources = taps.Where(owner => IsTap(owner) && IsFlowSource(owner, duct)).ToArray();
        if(sources.Length != 1) {
            return null;
        }
        Element source = sources[0];
        var outlets = taps.Where(owner => owner.Id != source.Id && PortFlow(owner, duct) > 0.01).ToArray();
        Connector inlet = Port(source, duct);
        XYZ sourceDirection = ExternalDirection(source, inlet);
        if(sourceDirection.IsZeroLength()) {
            return null;
        }
        XYZ axis = (ends[1].Origin - ends[0].Origin).Normalize();
        var candidates = outlets.Where(IsTap).Select(owner => {
            Connector port = Port(owner, duct);
            XYZ direction = ExternalDirection(owner, port);
            double angle = direction.IsZeroLength() ? double.NaN : 180 - sourceDirection.AngleTo(direction) * 180 / Math.PI;
            double distance = Math.Abs((port.Origin - inlet.Origin).DotProduct(axis));
            return (Owner: owner, Port: port, Angle: angle, Distance: distance);
        }).ToArray();
        var selected = candidates.Where(item => item.Angle <= 5
                && item.Distance < AxialHalfWidth(inlet, axis) + AxialHalfWidth(item.Port, axis))
            .OrderBy(item => item.Distance).ThenBy(item => item.Owner.Id.GetIdValue()).FirstOrDefault();
        if(selected.Owner is null && outlets.Length == 1) {
            selected = candidates.FirstOrDefault(item => item.Angle > 5);
        }
        Element? outlet = selected.Owner;
        if(outlet is null || tap.Id != source.Id && tap.Id != outlet.Id) {
            return null;
        }
        if(tap.Id == outlet.Id) {
            return new Coefficient(0, "Fitting");
        }

        GetTapFlows(outlet, duct, ends, all, true);
        var other = outlets.Where(owner => owner.Id != outlet.Id).ToArray();
        Coefficient result;
        if(selected.Angle <= 5 && other.Length == 0) {
            result = new Coefficient(0, "Fitting");
            _excluded.Add(source.Id);
            _forceZero.Add(source.Id);
        } else if(selected.Angle <= 5) {
            result = CalculateCollectorCross(duct, source, outlet, other, inlet.Origin, axis);
        } else {
            result = CalculateCollectorElbow(duct, source, outlet, selected.Angle);
        }
        if(IsFinite(result.Value)) {
            _excluded.Add(outlet.Id);
            _forceZero.Add(outlet.Id);
        }
        return result;
    }

    /// <summary>
    /// Рассчитывает прямой проход коллектора с боковыми отборами как крестовину.
    /// </summary>
    /// <param name="duct">Воздуховод коллектора.</param>
    /// <param name="source">Питающая врезка.</param>
    /// <param name="outlet">Выходная врезка на прямом проходе.</param>
    /// <param name="other">Остальные выходы коллектора.</param>
    /// <param name="inlet">Координата питающего коннектора во внутренних единицах Revit.</param>
    /// <param name="axis">Единичный вектор оси коллектора.</param>
    /// <returns>КМС узла и расход и площадь ветви, выбранной по диктующему пути или балансу.</returns>
    private Coefficient CalculateCollectorCross(Duct duct, Element source, Element outlet, Element[] other,
        XYZ inlet, XYZ axis) {
        var (sourceIn, sourceOut) = InputOutput(Connectors(source));
        var (outletIn, outletOut) = InputOutput(Connectors(outlet));
        Connector common = _supply ? sourceIn : sourceOut;
        Connector pass = _supply ? outletOut : outletIn;
        double commonFlow = PortFlow(source, duct);
        double passFlow = PortFlow(outlet, duct);
        var branches = other.Select(owner =>
            (Owner: owner, Side: (Port(owner, duct).Origin - inlet).DotProduct(axis) < 0 ? -1 : 1)).ToArray();
        var sideFlows = branches.GroupBy(item => item.Side).ToDictionary(group => group.Key,
            group => group.Sum(item => PortFlow(item.Owner, duct)));
        int side = sideFlows.OrderByDescending(item => item.Value).ThenBy(item => item.Key).First().Key;
        var branch = branches.OrderBy(item => Position(item.Owner)).First();
        int branchPosition = Position(branch.Owner);
        bool onPass = Position(outlet) < int.MaxValue || branchPosition < int.MaxValue
            ? Position(outlet) <= branchPosition : passFlow >= sideFlows[side];
        if(!onPass && branchPosition < int.MaxValue) {
            side = branch.Side;
        }
        double branchArea = Area(duct);
        double branchFlow = sideFlows[side];
        double passRatio = Area(pass) / Area(common);
        double branchRatio = branchArea / Area(common);
        double flowRatio = branchFlow / commonFlow;
        JunctionCase kind = SelectJunctionCase(_supply, onPass, common.Shape == ConnectorProfileType.Rectangular);
        double value = AerodynamicFormulas.Junction(kind, passRatio, branchRatio, flowRatio);
        return new Coefficient(value, $"Cross{kind}",
            Sizes([common, pass, Connectors(duct)[0]]), onPass ? Area(pass) : branchArea, onPass ? passFlow : branchFlow,
            CoefficientDetails.Junction($"Cross{kind}", kind, passRatio, branchRatio, flowRatio, value));
    }

    /// <summary>
    /// Рассчитывает угловой выход коллектора после проверки баланса расходов источника и выхода.
    /// </summary>
    /// <param name="duct">Воздуховод коллектора.</param>
    /// <param name="source">Питающая врезка.</param>
    /// <param name="outlet">Выходная врезка.</param>
    /// <param name="angle">Угол поворота потока в градусах.</param>
    /// <returns>КМС обычного отвода или колена с изменением сечения.</returns>
    private Coefficient CalculateCollectorElbow(Duct duct, Element source, Element outlet, double angle) {
        var sourcePort = Connectors(source).First(connector => !HasReference(connector, duct.Id));
        var outletPort = Connectors(outlet).First(connector => !HasReference(connector, duct.Id));
        Element sourceBranch = ConnectedOwner(sourcePort) ?? throw new InvalidOperationException();
        Element outletBranch = ConnectedOwner(outletPort) ?? throw new InvalidOperationException();
        if(Math.Abs(PortFlow(source, duct) - PortFlow(outlet, duct)) > Math.Max(1, PortFlow(source, duct) * 0.005)) {
            throw new InvalidOperationException();
        }
        return ElbowBetweenBranches(sourceBranch, outletBranch, Connectors(outlet)[0], angle);
    }

    /// <summary>
    /// Выбирает формулу колена по соотношению площадей. При равных площадях использует профиль коннектора отвода.
    /// </summary>
    /// <param name="sourceBranch">Элемент питающей ветви.</param>
    /// <param name="outletBranch">Элемент выходной ветви.</param>
    /// <param name="connector">Коннектор для определения профиля и размеров отвода.</param>
    /// <param name="angle">Угол поворота потока в градусах.</param>
    /// <returns>КМС колена и геометрическое уточнение к названию.</returns>
    private static Coefficient ElbowBetweenBranches(Element sourceBranch, Element outletBranch, Connector connector,
        double angle) {
        string suffix = $"{(angle <= 30 ? 30 : angle <= 45 ? 45 : angle <= 60 ? 60 : 90)}° {Sizes([connector, connector])}";
        double firstArea = Area(sourceBranch);
        double otherArea = Area(outletBranch);
        if(Math.Abs(firstArea - otherArea) > 1e-9) {
            double ratio = otherArea / firstArea;
            double value = 0.4 + 0.7 * ratio * ratio;
            return new Coefficient(value, "TransitionElbow", suffix,
                calculation: CoefficientDetails.TransitionElbow(otherArea, firstArea, true, value));
        }
        return Elbow(connector, angle, 150, suffix);
    }

    /// <summary>
    /// Вычисляет половину протяжённости сечения порта в проекции на ось воздуховода.
    /// </summary>
    /// <param name="port">Коннектор врезки.</param>
    /// <param name="axis">Единичный вектор оси воздуховода.</param>
    /// <returns>Полуширина проекции во внутренних единицах Revit.</returns>
    private static double AxialHalfWidth(Connector port, XYZ axis) {
        double x = axis.DotProduct(port.CoordinateSystem.BasisX);
        double y = axis.DotProduct(port.CoordinateSystem.BasisY);
        return port.Shape == ConnectorProfileType.Round ? port.Radius * Math.Sqrt(x * x + y * y)
            : 0.5 * (Math.Abs(x) * port.Width + Math.Abs(y) * port.Height);
    }

    /// <summary>
    /// Определяет направление ответвления от порта к остальному коннектору врезки.
    /// </summary>
    /// <param name="tap">Врезка.</param>
    /// <param name="port">Коннектор врезки, обращённый к магистрали.</param>
    /// <returns>Вектор между центрами коннекторов или нулевой вектор при отсутствии второй стороны.</returns>
    private static XYZ ExternalDirection(Element tap, Connector port) =>
        (Connectors(tap).FirstOrDefault(connector => connector.Id != port.Id)?.Origin ?? port.Origin) - port.Origin;

    /// <summary>
    /// Проверяет признаки заглушённого коллектора. На обоих торцах должны быть заглушки и расход не выше 0,01 м³/ч по модулю.
    /// </summary>
    /// <param name="ends">Торцевые коннекторы.</param>
    /// <param name="all">Все коннекторы, среди которых требуется минимум четыре.</param>
    /// <returns>Признак заглушённого коллектора.</returns>
    private static bool IsCapped(Connector[] ends, Connector[] all) =>
        all.Length >= 4 && ends.All(connector => Math.Abs(ConvertFlow(connector.Flow)) <= 0.01
            && connector.AllRefs.Cast<Connector>().Any(reference =>
                reference.Owner is FamilyInstance { MEPModel: MechanicalFitting { PartType: PartType.Cap } }));

    /// <summary>
    /// Собирает уникальные боковые врезки и терминалы по связям коннекторов, исключая торцы.
    /// </summary>
    /// <param name="duct">Магистраль.</param>
    /// <param name="ends">Два торцевых коннектора.</param>
    /// <param name="all">Все коннекторы магистрали.</param>
    /// <returns>Подключённые сбоку элементы без повторов по идентификатору.</returns>
    private static Element[] SideTaps(Duct duct, Connector[] ends, Connector[] all) =>
        all.Where(connector => !ends.Any(end => end.Origin.IsAlmostEqualTo(connector.Origin)))
            .SelectMany(connector => connector.AllRefs.Cast<Connector>())
            .Select(reference => reference.Owner)
            .Where(owner => owner.Id != duct.Id && (IsTap(owner) || Is(owner, BuiltInCategory.OST_DuctTerminal)))
            .GroupBy(owner => owner.Id).Select(set => set.First()).ToArray();

    /// <summary>
    /// Строит баланс магистрали. Для обычной сети отсчитывает отборы от начала потока. Для заглушённого
    /// коллектора распределяет поток от питающей врезки в обе стороны вдоль оси воздуховода.
    /// </summary>
    /// <param name="duct">Магистральный воздуховод.</param>
    /// <param name="ends">Торцевые коннекторы.</param>
    /// <param name="all">Все торцевые и боковые коннекторы.</param>
    /// <param name="capped">Признак заглушённой магистрали.</param>
    /// <param name="additionalBranch">Дополнительное боковое ответвление для расчёта пары.</param>
    /// <returns>Общий и проходной расходы в м³/ч по идентификаторам боковых элементов.</returns>
    /// <exception cref="InvalidOperationException">Обнаружено несколько питающих врезок или не соблюдается допустимый баланс расходов.</exception>
    private Dictionary<ElementId, (double Common, double Pass)> ReadTapFlows(Duct duct, Connector[] ends,
        Connector[] all, bool capped, Element? additionalBranch = null) {
        var side = SideTaps(duct, ends, all);
        var sources = side.Where(owner => IsTap(owner) && IsFlowSource(owner, duct)).ToArray();
        if(sources.Length > 1) {
            throw new InvalidOperationException();
        }
        if(capped && sources.Length == 1) {
            var inlet = Port(sources[0], duct);
            XYZ axis = (ends[1].Origin - ends[0].Origin).Normalize();
            double distanceTolerance = UnitUtils.ConvertToInternalUnits(1, UnitTypeId.Millimeters);
            var outlets = side.Where(owner => owner.Id != sources[0].Id)
                .Select(owner => (Id: owner.Id, Offset: (Port(owner, duct).Origin - inlet.Origin).DotProduct(axis),
                    Flow: PortFlow(owner, duct))).ToArray();
            double outletFlow = outlets.Sum(item => item.Flow);
            double inletFlow = PortFlow(sources[0], duct);
            if(Math.Abs(inletFlow - outletFlow) > Math.Max(1, inletFlow * 0.005)) {
                throw new InvalidOperationException();
            }
            var result = new Dictionary<ElementId, (double Common, double Pass)>();
            foreach(int direction in new[] { -1, 1 }) {
                var branch = outlets.Where(item => direction * item.Offset > distanceTolerance)
                    .Select(item => (item.Id, Distance: Math.Abs(item.Offset), item.Flow)).ToArray();
                CalculateStations(branch, branch.Sum(item => item.Flow), result);
            }
            double remaining = outlets.Where(item => Math.Abs(item.Offset) > distanceTolerance).Sum(item => item.Flow);
            foreach(var item in outlets.Where(item => Math.Abs(item.Offset) <= distanceTolerance)) {
                result.Add(item.Id, (outletFlow, remaining));
            }
            return result;
        }
        var start = ends.OrderByDescending(connector => connector.Flow).First();
        double startFlow = ConvertFlow(start.Flow);
        XYZ origin = start.Origin;
        if(sources.Length == 1) {
            origin = TapPoint(sources[0], duct);
            startFlow = Math.Max(startFlow, Math.Max(
                ConvertFlow(duct.GetParamValueOrDefault<double>(BuiltInParameter.RBS_DUCT_FLOW_PARAM)),
                _sectionFlows.TryGetValue(duct.Id, out double sectionFlow) ? sectionFlow : 0));
        }
        IEnumerable<Element> branchOwners = side.Where(owner => !sources.Contains(owner));
        if(additionalBranch is not null && !ends.Any(end => HasReference(end, additionalBranch.Id))) {
            branchOwners = branchOwners.Append(additionalBranch);
        }
        var branches = branchOwners.Select(owner =>
            (Id: owner.Id, Distance: TapPoint(owner, duct).DistanceTo(origin), Flow: BranchFlow(owner)))
            .ToArray();
        var flows = new Dictionary<ElementId, (double Common, double Pass)>();
        double current = CalculateStations(branches, startFlow, flows);
        var positiveEnds = ends.Where(connector => connector.Flow > 0).ToArray();
        var ending = sources.Length == 1 && positiveEnds.Length > 0 ? positiveEnds : ends;
        if(Math.Abs(current - ConvertFlow(ending.Min(connector => connector.Flow))) > Math.Max(1, startFlow * 0.005)) {
            throw new InvalidOperationException();
        }
        return flows;
    }

    /// <summary>
    /// Группирует отборы с расстоянием до первого отбора станции не более 1 мм.
    /// Вся станция получает общий расход до отбора и остаточный расход после вычитания её ветвей.
    /// </summary>
    /// <param name="entries">Элементы с расстояниями во внутренних единицах Revit и расходами ответвлений в м³/ч.</param>
    /// <param name="startFlow">Расход до первого отбора, м³/ч.</param>
    /// <param name="result">Словарь, в который добавляются общий и остаточный расходы врезок.</param>
    /// <returns>Остаточный расход после последнего отбора, м³/ч.</returns>
    /// <exception cref="InvalidOperationException">Суммарный отбор станции превышает входящий расход более чем на 0,01 м³/ч.</exception>
    private static double CalculateStations(IEnumerable<(ElementId Id, double Distance, double Flow)> entries,
        double startFlow, Dictionary<ElementId, (double Common, double Pass)> result) {
        var branches = entries.OrderBy(item => item.Distance).ToArray();
        double tolerance = UnitUtils.ConvertToInternalUnits(1, UnitTypeId.Millimeters);
        double current = startFlow;
        for(int index = 0; index < branches.Length;) {
            int next = index + 1;
            double flow = branches[index].Flow;
            while(next < branches.Length && branches[next].Distance - branches[index].Distance <= tolerance) {
                flow += branches[next++].Flow;
            }
            if(flow > current + 0.01) {
                throw new InvalidOperationException();
            }
            double remaining = Math.Max(0, current - flow);
            for(; index < next; index++) {
                result.Add(branches[index].Id, (current, remaining));
            }
            current = remaining;
        }
        return current;
    }

    /// <summary>
    /// Проверяет, питает ли врезка воздуховод при данном типе системы.
    /// </summary>
    /// <param name="tap">Проверяемая врезка.</param>
    /// <param name="duct">Воздуховод, для которого строится баланс.</param>
    /// <returns>Признак подачи расхода в магистраль.</returns>
    private bool IsFlowSource(Element tap, Element duct) {
        var (inlet, outlet) = InputOutput(Connectors(tap));
        return ConnectedOwner(_supply ? outlet : inlet)?.Id == duct.Id;
    }

    /// <summary>
    /// Определяет расход ответвления по терминалу, секции подключённой ветви или секции врезки.
    /// </summary>
    /// <param name="tap">Терминал, врезка или дополнительный элемент ответвления.</param>
    /// <returns>Расход ответвления в м³/ч.</returns>
    private double BranchFlow(Element tap) {
        if(Is(tap, BuiltInCategory.OST_DuctTerminal)) {
            return TerminalFlow(tap);
        }
        var (inlet, outlet) = InputOutput(tap);
        Element? branch = ConnectedOwner(_supply ? outlet : inlet);
        return branch is not null && _sectionFlows.TryGetValue(branch.Id, out double flow) ? flow : MaxFlow(tap);
    }

    /// <summary>
    /// Возвращает расход терминала или наибольший расход секции, содержащей элемент.
    /// </summary>
    /// <param name="element">Терминал или элемент сети с индексом расхода по секциям.</param>
    /// <returns>Расход в м³/ч.</returns>
    private double MaxFlow(Element element) => Is(element, BuiltInCategory.OST_DuctTerminal)
        ? TerminalFlow(element) : _sectionFlows[element.Id];

    /// <summary>
    /// Выбирает входной коннектор элемента. Для воздуховода использует ранжирование торцов по расходу и тип системы.
    /// </summary>
    /// <param name="element">Воздуховод, терминал или фитинг.</param>
    /// <returns>Коннектор, принятый за вход.</returns>
    private Connector DuctInlet(Element element) => InputOutput(element).Inlet;

    /// <summary>Определяет вход и выход с учётом особенностей воздуховодов и терминалов.</summary>
    private (Connector Inlet, Connector Outlet) InputOutput(Element element) {
        var connectors = Connectors(element);
        if(Is(element, BuiltInCategory.OST_DuctTerminal)) {
            return (connectors[0], connectors[0]);
        }
        if(Is(element, BuiltInCategory.OST_DuctCurves)) {
            var ranked = connectors.OrderByDescending(connector => connector.Flow).ToArray();
            return _supply ? (ranked[0], ranked[ranked.Length - 1]) : (ranked[ranked.Length - 1], ranked[0]);
        }
        return InputOutput(connectors);
    }

    /// <summary>
    /// Определяет точку подключения врезки к магистрали.
    /// </summary>
    /// <param name="tap">Врезка или терминал.</param>
    /// <param name="duct">Магистральный воздуховод.</param>
    /// <returns>Центр порта во внутренних координатах Revit.</returns>
    private static XYZ TapPoint(Element tap, Element duct) =>
        Port(tap, duct).Origin;

    /// <summary>
    /// Находит коннектор ответвления, связанный с магистралью.
    /// </summary>
    /// <param name="tap">Боковая врезка или терминал.</param>
    /// <param name="duct">Магистральный воздуховод.</param>
    /// <returns>Коннектор со стороны магистрали.</returns>
    private static Connector Port(Element tap, Element duct) =>
        Connectors(tap).First(connector => HasReference(connector, duct.Id));

    /// <summary>
    /// Читает абсолютный расход через порт коллектора.
    /// </summary>
    /// <param name="tap">Боковая врезка или терминал.</param>
    /// <param name="duct">Магистральный воздуховод.</param>
    /// <returns>Модуль расхода в м³/ч.</returns>
    private static double PortFlow(Element tap, Element duct) => Math.Abs(ConvertFlow(Port(tap, duct).Flow));

    /// <summary>
    /// Определяет позицию первого появления элемента на диктующем пути.
    /// </summary>
    /// <param name="element">Проверяемый элемент.</param>
    /// <returns>Номер позиции от нуля или максимальное значение int для элемента вне пути.</returns>
    private int Position(Element element) => _positions.TryGetValue(element.Id, out int position)
        ? position : int.MaxValue;

    /// <summary>
    /// Проверяет, допустим ли расчётный коэффициент для записи в модель.
    /// </summary>
    /// <param name="value">Результат расчёта.</param>
    /// <returns>Признак конечного числа.</returns>
    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    /// <summary>
    /// Проверяет, соединён ли коннектор с указанным элементом по связям Revit.
    /// </summary>
    /// <param name="connector">Коннектор со списком связей.</param>
    /// <param name="id">Идентификатор искомого владельца связанного коннектора.</param>
    /// <returns>Признак наличия связи.</returns>
    private static bool HasReference(Connector connector, ElementId id) =>
        connector.AllRefs.Cast<Connector>().Any(reference => reference.Owner.Id == id);

    /// <summary>
    /// Проверяет, относится ли фитинг к регулируемым врезкам Revit.
    /// </summary>
    /// <param name="element">Проверяемый элемент.</param>
    /// <returns>Признак типа TapAdjustable.</returns>
    private static bool IsTap(Element element) => Is(element, BuiltInCategory.OST_DuctFitting)
        && element is FamilyInstance { MEPModel: MechanicalFitting { PartType: PartType.TapAdjustable } };

    /// <summary>
    /// Проверяет, близко ли направление к перпендикуляру с допуском 10°.
    /// </summary>
    /// <param name="direction">Проверяемый геометрический вектор.</param>
    /// <param name="axis">Ось, относительно которой измеряется угол.</param>
    /// <returns>Признак угла от 80° до 100°. Нулевой вектор отклоняется.</returns>
    private static bool IsPerpendicular(XYZ direction, XYZ axis) => !direction.IsZeroLength()
        && Math.Abs(direction.AngleTo(axis) * 180 / Math.PI - 90) <= 10;

    /// <summary>
    /// Выбирает КМС терминала на конце пути или формулу бокового отверстия.
    /// Открытый конец воздуховода в последней секции влияет на выбор случая.
    /// </summary>
    /// <param name="terminal">Воздухораспределитель.</param>
    /// <param name="coefficient">КМС, заданный параметром терминала, или ноль.</param>
    /// <returns>КМС конечного терминала или бокового отверстия с параметрами магистрали.</returns>
    private Coefficient CalculateTerminal(Element terminal, double coefficient) {
        if(_path[0].GetElementIds().Contains(terminal.Id) || !_positions.ContainsKey(terminal.Id)) {
            return new Coefficient(coefficient, "Terminal");
        }

        ICollection<ElementId> lastIds = _path[_path.Count - 1].GetElementIds();
        if(lastIds.Contains(terminal.Id) && !lastIds.Select(document.GetElement)
                .Any(element => Is(element, BuiltInCategory.OST_DuctCurves)
                    && Connectors(element).Any(connector => !connector.IsConnected))) {
            return new Coefficient(coefficient, _supply ? "AirIntake" : "AirDischarge");
        }

        Element duct = Connectors(terminal)[0].AllRefs.Cast<Connector>().Select(reference => reference.Owner)
            .Last(owner => Is(owner, BuiltInCategory.OST_DuctCurves));
        double ductArea = Area(duct);
        double ductFlow = _sectionFlows[terminal.Id];
        double areaRatio = Area(terminal) / ductArea;
        double flowRatio = TerminalFlow(terminal) / ductFlow;
        var lookup = AerodynamicFormulas.TerminalSideHole(areaRatio, flowRatio);
        return new Coefficient(lookup.Value, "SideHole", area: ductArea, flow: ductFlow,
            calculation: new ElementCalculation("SideHole", "Fₒ/F, Lₒ/L → ζ",
                $"Fₒ/F = {areaRatio:G8}, Lₒ/L = {flowRatio:G8}, ζ = {lookup.Value:G8}", lookup, variables: [
                    new("Fₒ/F", "VariableTerminalAreaRatio", areaRatio),
                    new("Lₒ/L", "VariableTerminalFlowRatio", flowRatio),
                    new("ζ", "VariableCoefficient", lookup.Value)
                ]));
    }

    /// <summary>
    /// Выбирает формулу отвода по профилю коннектора. Читает радиус закругления у типа фитинга.
    /// </summary>
    /// <param name="element">Экземпляр круглого или прямоугольного отвода.</param>
    /// <returns>КМС отвода, номинальный угол и размеры для отчёта.</returns>
    private Coefficient CalculateElbow(FamilyInstance element) {
        Connector connector = Connectors(element)[0];
        double angle = connector.Angle * 180 / Math.PI;
        double rounding = document.GetElement(element.GetTypeId()).GetParamValueOrDefault<double>("Закругление", 150);
        if(rounding != 150) {
            rounding = Millimeters(rounding);
        }
        return Elbow(connector, angle, rounding);
    }

    /// <summary>Вычисляет КМС отвода и сохраняет формулу или выбранный табличный коэффициент.</summary>
    /// <param name="connector">Коннектор, задающий профиль и размеры.</param>
    /// <param name="angle">Угол в градусах.</param>
    /// <param name="rounding">Радиус закругления в мм.</param>
    /// <param name="suffix">Готовое описание геометрии узла, если оно было построено ранее.</param>
    /// <returns>КМС и детализация расчёта отвода.</returns>
    private static Coefficient Elbow(Connector connector, double angle, double rounding, string? suffix = null) {
        int nominalAngle = angle <= 30 ? 30 : angle <= 45 ? 45 : angle <= 60 ? 60 : 90;
        suffix ??= $"{nominalAngle}° {Sizes([connector, connector])}";
        if(connector.Shape == ConnectorProfileType.Round) {
            var lookup = AerodynamicFormulas.RoundElbow(angle);
            return new Coefficient(lookup.Value, "RoundElbow", suffix, calculation:
                new ElementCalculation("RoundElbow", "α → ζ", $"α = {angle:G8}°, ζ = {lookup.Value:G8}", lookup,
                    variables: [
                        new("α", "VariableTurnAngle", angle, "UnitDegree"),
                        new("ζ", "VariableCoefficient", lookup.Value)
                    ]));
        }
        double width = Millimeters(connector.Width);
        double height = Millimeters(connector.Height);
        double value = AerodynamicFormulas.RectangularElbow(width, height, angle, rounding);
        return new Coefficient(value, "RectangularElbow", suffix,
            calculation: CoefficientDetails.RectangularElbow(width, height, angle, rounding, value));
    }

    /// <summary>
    /// Рассчитывает угол по разности ширин и длине перехода. Выбирает таблицу сужения или расширения по площадям входа и выхода.
    /// </summary>
    /// <param name="element">Экземпляр перехода между сечениями.</param>
    /// <returns>Табличный КМС и соотношение размеров или площадей, по которому выбрана строка.</returns>
    private Coefficient CalculateTransition(FamilyInstance element) {
        var (inlet, outlet) = InputOutput(Connectors(element));
        double length = Millimeters(inlet.Origin.DistanceTo(outlet.Origin));
        if(length <= 0) {
            throw new InvalidOperationException();
        }
        double inletWidth = Width(inlet);
        double outletWidth = Width(outlet);
        double angle = Math.Atan(Math.Abs(inletWidth - outletWidth) / length) * 180 / Math.PI;
        double inletArea = Area(inlet);
        double outletArea = Area(outlet);
        bool narrows = inletArea > outletArea;
        double? outletDiameter = narrows ? ExpectedDiameter(outlet) : null;
        double ratio = outletDiameter is double diameter ? length / diameter : inletArea / outletArea;
        var lookup = narrows ? AerodynamicFormulas.Confuser(ratio, angle)
            : AerodynamicFormulas.Diffuser(ratio, angle, inlet.Shape == ConnectorProfileType.Round);
        string key = narrows ? "Confuser" : "Diffuser";
        string ratioName = narrows ? "l/d" : "F₁/F₂";
        var variables = new List<CalculationVariable> {
            new("b₁", "VariableInletWidth", inletWidth, "UnitMillimeter"),
            new("b₂", "VariableOutletWidth", outletWidth, "UnitMillimeter"),
            new("l", "VariableTransitionLength", length, "UnitMillimeter"),
            new("α", "VariableTransitionAngle", angle, "UnitDegree")
        };
        if(outletDiameter.HasValue) {
            variables.Add(new("d", "VariableOutletDiameter", outletDiameter, "UnitMillimeter"));
        } else {
            variables.Add(new("F₁", "VariableInletArea", inletArea, "UnitArea"));
            variables.Add(new("F₂", "VariableOutletArea", outletArea, "UnitArea"));
        }
        variables.Add(new("ζ", "VariableCoefficient", lookup.Value));
        return new Coefficient(lookup.Value, key, Sizes([inlet, outlet]), calculation:
            new ElementCalculation(key, $"α = arctan(|b₁ − b₂|/l) × 180/π\n{ratioName}, α → ζ",
                $"α = arctan(|{inletWidth:G8} − {outletWidth:G8}|/{length:G8}) × 180/π = {angle:G8}°\n{ratioName} = {ratio:G8}, ζ = {lookup.Value:G8}", lookup,
                variables));
    }

    /// <summary>
    /// Назначает ствол, проход и ответвления тройника или крестовины до вычисления КМС.
    /// Прямой проход отклоняется от оси ствола не более чем на 5 градусов относительно точки вставки.
    /// </summary>
    /// <param name="fitting">Экземпляр тройника или крестовины.</param>
    /// <param name="cross">Признак крестовины с четырьмя коннекторами. Для тройника ожидаются три.</param>
    /// <returns>КМС выбранного прохода или ответвления и расчётные параметры строки.</returns>
    private Coefficient CalculateJunction(FamilyInstance fitting, bool cross) {
        Connector[] connectors = Connectors(fitting);
        if(connectors.Length != (cross ? 4 : 3)) {
            throw new InvalidOperationException();
        }
        var (inlet, outlet) = InputOutput(connectors);
        bool rectangular = inlet.Shape == ConnectorProfileType.Rectangular;
        bool closedTee = !cross && connectors.Any(connector => connector.Flow == 0);
        var body = connectors.OrderByDescending(connector => connector.Flow).First();
        if(closedTee) {
            var active = connectors.Where(connector => connector.Flow > 0).OrderByDescending(Area)
                .ThenBy(connector => connector.Direction != (_supply ? FlowDirectionType.In : FlowDirectionType.Out))
                .ToArray();
            if(active.Length != 2) {
                throw new InvalidOperationException();
            }
            return Junction(_supply ? JunctionCase.SupplySeparation : JunctionCase.ExhaustMerger,
                active[0], connectors.First(connector => connector.Flow == 0), active[1], connectors, false, false);
        }

        XYZ center = ((LocationPoint) fitting.Location).Point;
        var other = connectors.Where(connector => connector.Id != body.Id).ToArray();
        Connector? pass = other.FirstOrDefault(connector =>
            Math.Abs((body.Origin - center).AngleTo(connector.Origin - center) * 180 / Math.PI - 180) <= 5);
        bool supply = cross ? _supply : body.Direction == FlowDirectionType.Bidirectional
            ? _supply : body.Direction == FlowDirectionType.In;
        if(pass is null && !cross) {
            Connector yBranch = other.OrderByDescending(connector => connector.Flow).First();
            return Junction(supply ? JunctionCase.SupplySeparation : JunctionCase.ExhaustMerger,
                body, other.First(connector => connector.Id != yBranch.Id), yBranch, connectors, false, false);
        }
        if(pass is null) {
            throw new InvalidOperationException();
        }

        Connector selected = supply ? outlet : inlet;
        bool onPass = selected.Id == pass.Id;
        var branches = other.Where(connector => connector.Id != pass.Id).ToArray();
        Connector branch = onPass ? branches.OrderByDescending(connector => connector.Flow).First()
            : branches.First(connector => connector.Id == selected.Id);
        JunctionCase kind = SelectJunctionCase(supply && (!cross || onPass), onPass, rectangular);
        if(!cross && pass.Flow == 0) {
            kind = supply ? JunctionCase.SupplySeparation : JunctionCase.ExhaustMerger;
            onPass = false;
        }
        return Junction(kind, body, pass, branch, connectors, onPass, cross);
    }

    /// <summary>
    /// Выбирает формулу узла по направлению потока, роли ветви и профилю.
    /// </summary>
    /// <param name="supply">Признак расчёта на нагнетание.</param>
    /// <param name="pass">Признак проходной ветви.</param>
    /// <param name="rectangular">Признак прямоугольного профиля.</param>
    /// <returns>Расчётный случай для передачи в формулу КМС.</returns>
    private static JunctionCase SelectJunctionCase(bool supply, bool pass, bool rectangular) =>
        (supply, pass, rectangular) switch {
            (true, true, _) => JunctionCase.SupplyPass,
            (true, false, true) => JunctionCase.SupplyRectangularBranch,
            (true, false, false) => JunctionCase.SupplyRoundBranch,
            (false, true, true) => JunctionCase.ExhaustRectangularPass,
            (false, true, false) => JunctionCase.ExhaustRoundPass,
            (false, false, true) => JunctionCase.ExhaustRectangularBranch,
            _ => JunctionCase.ExhaustRoundBranch
        };

    /// <summary>
    /// Преобразует площади и расход коннекторов в безразмерные отношения для формулы КМС.
    /// </summary>
    /// <param name="kind">Выбранный расчётный случай.</param>
    /// <param name="body">Коннектор общего ствола.</param>
    /// <param name="pass">Коннектор прохода.</param>
    /// <param name="branch">Коннектор ответвления.</param>
    /// <param name="connectors">Коннекторы, размеры которых показываются в названии строки.</param>
    /// <param name="onPass">Признак того, что строка относится к проходу.</param>
    /// <param name="cross">Признак крестовины. Для неё расход и площадь строки определяются на этапе построения отчёта.</param>
    /// <returns>КМС и входные отношения площадей и расхода для детализации.</returns>
    private static Coefficient Junction(JunctionCase kind, Connector body, Connector pass, Connector branch,
        Connector[] connectors, bool onPass, bool cross) {
        double passArea = Area(pass) / Area(body);
        double branchArea = Area(branch) / Area(body);
        double branchFlow = branch.Flow / body.Flow;
        double value = AerodynamicFormulas.Junction(kind, passArea, branchArea, branchFlow);
        Connector reportConnector = onPass ? pass : branch;
        string key = cross ? $"Cross{kind}" : $"Tee{kind}";
        return new Coefficient(value, key, Sizes(connectors), cross ? null : Area(reportConnector),
            cross ? null : ConvertFlow(reportConnector.Flow),
            CoefficientDetails.Junction(key, kind, passArea, branchArea, branchFlow, value));
    }

    /// <summary>
    /// Выбирает активные вход и выход по направлению. Среди кандидатов приоритет у соседнего элемента
    /// на диктующем пути, затем у большего расхода и площади. Оставшуюся ничью разрешает порядок коннекторов.
    /// </summary>
    /// <param name="connectors">Стабильно упорядоченные HVAC-коннекторы элемента.</param>
    /// <returns>Входной и выходной коннекторы.</returns>
    private (Connector Inlet, Connector Outlet) InputOutput(Connector[] connectors) {
        var ordered = connectors.Where(connector => connector.Flow > 0)
            .OrderBy(connector => !_positions.ContainsKey(ConnectedOwner(connector)?.Id ?? ElementId.InvalidElementId))
            .ThenByDescending(connector => connector.Flow).ThenByDescending(Area).ToArray();
        return (ordered.First(connector => connector.Direction == FlowDirectionType.In),
            ordered.First(connector => connector.Direction == FlowDirectionType.Out));
    }

    /// <summary>
    /// Находит связанный воздуховод, фитинг, оборудование или арматуру в стабильном порядке.
    /// </summary>
    /// <param name="connector">Коннектор, связанный с соседними элементами.</param>
    /// <returns>Последний подходящий владелец при сортировке по UniqueId и номеру связанного коннектора или null.</returns>
    private static Element? ConnectedOwner(Connector connector) => connector.AllRefs.Cast<Connector>()
        .OrderBy(reference => reference.Owner.UniqueId, StringComparer.Ordinal).ThenBy(reference => reference.Id)
        .Select(reference => reference.Owner).LastOrDefault(owner => owner.InAnyCategory([
            BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_MechanicalEquipment,
            BuiltInCategory.OST_DuctAccessory]));

    /// <summary>
    /// Индексирует первое вхождение каждого элемента в диктующий путь.
    /// </summary>
    /// <param name="path">Секции в порядке расчёта.</param>
    /// <returns>Позиции секций от нуля по идентификаторам элементов.</returns>
    private static Dictionary<ElementId, int> ReadPositions(IReadOnlyList<MEPSection> path) {
        var result = new Dictionary<ElementId, int>();
        for(int index = 0; index < path.Count; index++) {
            foreach(var id in path[index].GetElementIds()) {
                if(!result.ContainsKey(id)) {
                    result.Add(id, index);
                }
            }
        }
        return result;
    }

    /// <summary>
    /// Собирает максимальный расход секции для каждого входящего в неё элемента. Обход ограничен первыми 500 индексами.
    /// </summary>
    /// <param name="system">Рассчитанная система Revit.</param>
    /// <returns>Максимальные расходы в м³/ч по идентификаторам элементов.</returns>
    private static Dictionary<ElementId, double> ReadSectionFlows(MechanicalSystem system) {
        var result = new Dictionary<ElementId, double>();
        for(int index = 0; index < 500; index++) {
            MEPSection? section;
            try {
                section = system.GetSectionByIndex(index);
            } catch(Autodesk.Revit.Exceptions.ArgumentOutOfRangeException) {
                break;
            }
            if(section is null) {
                break;
            }
            foreach(var id in section.GetElementIds()) {
                double flow = ConvertFlow(section.Flow);
                if(!result.TryGetValue(id, out double existing) || existing < flow) {
                    result[id] = flow;
                }
            }
        }
        return result;
    }

    /// <summary>
    /// Вычисляет площадь коннектора по радиусу или по ширине и высоте.
    /// </summary>
    /// <param name="connector">Круглый или прямоугольный HVAC-коннектор.</param>
    /// <returns>Площадь сечения в м².</returns>
    private static double Area(Connector connector) => connector.Shape == ConnectorProfileType.Round
        ? UnitUtils.ConvertFromInternalUnits(Math.PI * connector.Radius * connector.Radius, UnitTypeId.SquareMeters)
        : UnitUtils.ConvertFromInternalUnits(connector.Width * connector.Height, UnitTypeId.SquareMeters);
    /// <summary>
    /// Получает размер коннектора для расчёта раскрытия перехода.
    /// </summary>
    /// <param name="connector">Круглый или прямоугольный коннектор.</param>
    /// <returns>Диаметр круглого или ширина прямоугольного коннектора в мм.</returns>
    private static double Width(Connector connector) => Millimeters(
        connector.Shape == ConnectorProfileType.Round ? 2 * connector.Radius : connector.Width);
    /// <summary>
    /// Вычисляет диаметр для отношения длины сужения к диаметру. Для прямоугольника используется формула 2bh/(b+h).
    /// </summary>
    /// <param name="connector">Выходной коннектор сужения.</param>
    /// <returns>Диаметр круглого сечения или эквивалентный диаметр в мм.</returns>
    private static double ExpectedDiameter(Connector connector) => connector.Shape == ConnectorProfileType.Round
        ? Width(connector)
        : Millimeters(2 * connector.Width * connector.Height / (connector.Width + connector.Height));
    /// <summary>
    /// Переводит длину из внутренних единиц Revit.
    /// </summary>
    /// <param name="value">Длина во внутренних единицах Revit.</param>
    /// <returns>Длина в мм.</returns>
    private static double Millimeters(double value) => UnitUtils.ConvertFromInternalUnits(value, UnitTypeId.Millimeters);
    /// <summary>
    /// Формирует размерную строку фитинга в стабильном геометрическом порядке.
    /// </summary>
    /// <param name="connectors">Коннекторы, которые требуется показать в названии.</param>
    /// <returns>Целые размеры в мм, разделённые дефисом. Круглые представлены диаметром, прямоугольные шириной и высотой.</returns>
    private static string Sizes(IEnumerable<Connector> connectors) => string.Join("-", connectors
        .OrderBy(connector => connector.Origin.X).ThenBy(connector => connector.Origin.Y)
        .ThenBy(connector => connector.Origin.Z).ThenBy(connector => connector.Id)
        .Select(connector => connector.Shape == ConnectorProfileType.Round
            ? ((int) Width(connector)).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : FormattableString.Invariant($"{(int) Width(connector)}x{(int) Millimeters(connector.Height)}")));
}

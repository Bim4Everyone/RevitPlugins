using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.KeySchedules;
using dosymep.Revit;

using RevitFinishing.Models.Finishing;

namespace RevitFinishing.Models;

internal class RevitRepository(UIApplication uiApplication) {
    public UIApplication UIApplication { get; } = uiApplication;
    public UIDocument ActiveUIDocument => UIApplication.ActiveUIDocument;
    public Application Application => UIApplication.Application;
    public Document Document => ActiveUIDocument.Document;

    public IList<Phase> GetPhases() {
        return Document
            .Phases
            .OfType<Phase>()
            .ToList();
    }

    /// <summary>Возвращает значения параметра помещений выбранной стадии.</summary>
    public IList<string> GetParamStringValues(Phase phase, BuiltInParameter param) {
        return GetRoomsOnPhase(phase)
            .OfType<Room>()
            .Select(x => x.GetParamValueOrDefault<string>(param))
            .Distinct()
            .ToList();
    }

    /// <summary>Возвращает уровни помещений выбранной стадии.</summary>
    public IEnumerable<Element> GetRoomLevels(Phase phase) {
        return GetRoomsOnPhase(phase)
            .OfType<Room>()
            .Select(x => x.Level)
            .Where(x => x != null)
            .GroupBy(x => new { x.Id, x.Name })
            .Select(g => g.First());
    }

    /// <summary>Отбирает экземпляры отделки по стадии возведения, категории и имени типа.</summary>
    public IReadOnlyCollection<FinishingElement> GetFinishingElementsOnPhase(
        FinishingCategory finishingCategory,
        IFinishingFactory factory,
        Phase phase) {
        var phaseFilter = CreatePhaseFilter(BuiltInParameter.PHASE_CREATED, phase);
        var parameterId = new ElementId(BuiltInParameter.ELEM_TYPE_PARAM);
        var valueProvider = new ParameterValueProvider(parameterId);
        var ruleEvaluator = new FilterStringContains();
#if REVIT_2021_OR_LESS
        FilterStringRule rule = new FilterStringRule(valueProvider, ruleEvaluator, finishingCategory.KeyWord, false);
#else
        var rule = new FilterStringRule(valueProvider, ruleEvaluator, finishingCategory.KeyWord);
#endif
        var parameterFilter = new ElementParameterFilter(rule);

        var categoryFilter = new ElementMulticategoryFilter(finishingCategory.Category);

        return new FilteredElementCollector(Document)
            .WherePasses(categoryFilter)
            .WhereElementIsNotElementType()
            .WherePasses(phaseFilter)
            .WherePasses(parameterFilter)
            .ToElements()
            .Select(x => factory.Create(x))
            .ToList();
    }

    /// <summary>Возвращает все помещения стадии для определения принадлежности отделки.</summary>
    public IReadOnlyCollection<Room> GetPhaseRooms(Phase phase) {
        using var collector = GetRoomsOnPhase(phase);
        return collector
            .OfType<Room>()
            .ToList();
    }

    /// <summary>Применяет выбранные фильтры только к помещениям указанной стадии.</summary>
    public IList<Room> GetRoomsByFilters(Phase phase, IList<ElementFilter> orFilters) {
        return GetRoomsOnPhase(phase)
            .WherePasses(new LogicalAndFilter(orFilters))
            .OfType<Room>()
            .ToList();
    }

    public IList<KeyFinishingType> GetKeyFinishingTypes() {
        Element schedule = new FilteredElementCollector(Document)
            .OfClass(typeof(ViewSchedule))
            .FirstOrDefault(x => x.Name == KeySchedulesConfig.Instance.RoomsFinishing.ScheduleName);

       return new FilteredElementCollector(Document, schedule.Id)
            .ToElements()
            .Select(x => new KeyFinishingType(x))
            .ToList();
    }

    // Использует одну выборку по стадии для заполнения списков и для расчёта.
    private FilteredElementCollector GetRoomsOnPhase(Phase phase) {
        return new FilteredElementCollector(Document)
            .OfCategory(BuiltInCategory.OST_Rooms)
            .WherePasses(CreatePhaseFilter(BuiltInParameter.ROOM_PHASE, phase));
    }

    // Сравнивает идентификатор стадии в параметре экземпляра с выбранной стадией.
    private static ElementParameterFilter CreatePhaseFilter(BuiltInParameter parameter, Phase phase) {
        var rule = ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(parameter), phase.Id);
        return new ElementParameterFilter(rule);
    }
}

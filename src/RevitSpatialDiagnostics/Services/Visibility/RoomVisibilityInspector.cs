using System;
using System.Collections.Generic;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI.Selection;

using dosymep.Revit;
using dosymep.SimpleServices;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services.Visibility;

/// <summary>Проверяет видимость помещения независимо от границ цели лупы и наличия марки.</summary>
internal sealed class RoomVisibilityInspector(ILocalizationService localization) : IRoomVisibilityInspector {
    private readonly ILocalizationService _localization = localization;
    private readonly Dictionary<long, HashSet<long>> _roomsByPlan = [];

    /// <inheritdoc />
    public RoomVisibility? TryInspectFast(Room room, ViewPlan plan, bool? insideCrop) {
        return Evaluate(room, plan, insideCrop, allowCollect: false);
    }

    /// <inheritdoc />
    public RoomVisibility Inspect(Room room, ViewPlan plan, bool? insideCrop) {
        return Evaluate(room, plan, insideCrop, allowCollect: true)!;
    }

    /// <inheritdoc />
    public void Invalidate(ElementId? planId) {
        if(planId == null) {
            _roomsByPlan.Clear();
        } else {
            _roomsByPlan.Remove(planId.GetIdValue());
        }
    }

    // Возвращает null только при отложенной выборке элементов в предварительной проверке.
    private RoomVisibility? Evaluate(Room room, ViewPlan plan, bool? insideCrop, bool allowCollect) {
        var result = new VisibilityEvidence(plan, _localization);
        result.Check(() => CheckPlacement(room, insideCrop, result));
        result.Check(() => CheckPhase(room, plan, result));
        result.Check(() => CheckHeight(room, plan, result));
        result.Check(() => CheckCategories(room, plan, result));
        result.Check(() => CheckDirectHide(room, plan, result));
        result.Check(() => CheckTemporaryHide(room, plan, result));
        result.Check(() => CheckWorkset(room, plan, result));
        result.Check(() => CheckFilters(room, plan, result));

        bool reveal = false;
        result.Check(() => reveal = plan.IsInTemporaryViewMode(TemporaryViewMode.RevealHiddenElements));
        if(reveal) {
            result.Uncertain("RoomVisibility.Reveal");
        }

        // Перестроение геометрии неактивного вида дорого. При явном скрытии собраны все настройки выше.
        bool? selectable = false;
        if(result.Hidden) {
            result.Check(() => CheckPhaseFilter(room, plan, result));
        } else if(!reveal) {
            result.Check(() => selectable = IsSelectable(room, plan, result, allowCollect));
        }

        if(!selectable.HasValue) {
            return null;
        }

        if(selectable.Value) {
            result.Check(() => result.ReferenceHidden = IsReferenceHidden(room, plan), optional: true);
        }

        return result.Resolve(selectable.Value, reveal);
    }

    // У неокружённого помещения с нулевой площадью всё ещё может быть доступное перекрестье.
    private static void CheckPlacement(Room room, bool? insideCrop, VisibilityEvidence result) {
        if(room.Location is not LocationPoint) {
            result.Hide("RoomVisibility.Unplaced");
        } else if(insideCrop == false) {
            result.Hide("RoomVisibility.Outside");
        } else if(insideCrop == null) {
            result.Uncertain("RoomVisibility.Partial");
        }
    }

    // Помещения разных стадий в одном и том же месте являются разными элементами.
    private static void CheckPhase(Room room, ViewPlan plan, VisibilityEvidence result) {
        var roomId = RevitRepository.GetPhase(room);
        var planId = plan.GetParamValueOrDefault(BuiltInParameter.VIEW_PHASE, ElementId.InvalidElementId);
        if(room.Document.GetElement(roomId) is not Phase roomPhase
           || plan.Document.GetElement(planId) is not Phase planPhase) {
            result.Uncertain("RoomVisibility.Incomplete");
        } else if(roomId != planId) {
            result.Hide("RoomVisibility.Phase", BuiltInParameter.VIEW_PHASE, roomPhase.Name, planPhase.Name);
        }
    }

    // Сравнивает отметки в координатах проекта. Местный диапазон может отличаться от секущей всего вида.
    private static void CheckHeight(Room room, ViewPlan plan, VisibilityEvidence result) {
        if(room.Document.GetElement(room.LevelId) is not Level level) {
            return;
        }

        using var range = plan.GetViewRange();
        var cutId = range.GetLevelId(PlanViewPlane.CutPlane);
        var cutLevel = cutId == PlanViewRange.Current ? plan.GenLevel : plan.Document.GetElement(cutId) as Level;
        if(cutLevel == null) {
            result.Uncertain("RoomVisibility.Incomplete");
            return;
        }

        double cut = cutLevel.ProjectElevation + range.GetOffset(PlanViewPlane.CutPlane);
        double bottom = level.ProjectElevation + room.BaseOffset;
        double top = room.UpperLimit is Level upper
            ? upper.ProjectElevation + room.LimitOffset
            : bottom + room.UnboundedHeight;
        if(cut < bottom || cut > top) {
            result.Uncertain(
                "RoomVisibility.Cut",
                BuiltInParameter.PLAN_VIEW_RANGE,
                UnitUtils.ConvertFromInternalUnits(cut, UnitTypeId.Millimeters),
                UnitUtils.ConvertFromInternalUnits(bottom, UnitTypeId.Millimeters),
                UnitUtils.ConvertFromInternalUnits(top, UnitTypeId.Millimeters));
        }
    }

    // Отключение постоянной отрисовки опорных линий не исключает выбор при наведении или через Tab.
    private static void CheckCategories(Room room, ViewPlan plan, VisibilityEvidence result) {
        if(plan.AreModelCategoriesHidden) {
            result.Hide("RoomVisibility.Model", BuiltInParameter.VIS_GRAPHICS_MODEL);
        }

        if(room.Category == null) {
            result.Uncertain("RoomVisibility.Incomplete");
        } else if(plan.GetCategoryHidden(room.Category.Id)) {
            result.Hide("RoomVisibility.Category", BuiltInParameter.VIS_GRAPHICS_MODEL);
        }
    }

    // Уточняет подсказку для доступного помещения без постоянно видимого перекрестья.
    private static bool IsReferenceHidden(Room room, ViewPlan plan) {
        var children = room.Category?.SubCategories;
        if(children == null) {
            return false;
        }

        foreach(Category child in children) {
            var category = child.GetBuiltInCategory();
            bool reference = category is BuiltInCategory.OST_RoomReferenceVisibility
                or BuiltInCategory.OST_RoomReference;
            if(reference && plan.CanCategoryBeHidden(child.Id) && plan.GetCategoryHidden(child.Id)) {
                return true;
            }
        }

        return false;
    }

    // Индивидуальное скрытие действует независимо от настроек категории.
    private static void CheckDirectHide(Room room, ViewPlan plan, VisibilityEvidence result) {
        if(room.IsHidden(plan)) {
            result.Hide("RoomVisibility.Direct", null, room.Number);
        }
    }

    // Само наличие режима изоляции не означает, что исключено именно это помещение.
    private static void CheckTemporaryHide(Room room, ViewPlan plan, VisibilityEvidence result) {
        if(plan.IsTemporaryHideIsolateActive()
           && !plan.IsElementVisibleInTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate, room.Id)) {
            result.Hide("RoomVisibility.Temporary");
        }
    }

    // Итоговая видимость учитывает и состояние набора, и правила отображения на виде.
    private static void CheckWorkset(Room room, ViewPlan plan, VisibilityEvidence result) {
        if(!room.Document.IsWorkshared || plan.IsWorksetVisible(room.WorksetId)) {
            return;
        }

        using var table = room.Document.GetWorksetTable();
        using var workset = table.GetWorkset(room.WorksetId);
        string name = workset?.Name ?? room.WorksetId.IntegerValue.ToString();
        result.Hide("RoomVisibility.Workset", BuiltInParameter.VIS_GRAPHICS_WORKSETS, name);
    }

    // Ошибка чтения одного фильтра не мешает проверить остальные.
    private static void CheckFilters(Room room, ViewPlan plan, VisibilityEvidence result) {
        foreach(var id in plan.GetFilters()) {
            result.Check(() => CheckFilter(room, plan, id, result));
        }
    }

    // Учитывает только включённые фильтры, скрывающие элементы данной категории или сохранённого набора.
    private static void CheckFilter(Room room, ViewPlan plan, ElementId id, VisibilityEvidence result) {
        if(!plan.GetIsFilterEnabled(id) || plan.GetFilterVisibility(id)) {
            return;
        }

        var filter = plan.Document.GetElement(id);
        bool matches;
        if(filter is SelectionFilterElement selection) {
            matches = selection.Contains(room.Id);
        } else if(filter is ParameterFilterElement parameters) {
            var categories = parameters.GetCategories();
            if(room.Category == null || !categories.Contains(room.Category.Id)) {
                return;
            }

            using var rules = parameters.GetElementFilter();
            matches = rules == null || rules.PassesFilter(room);
        } else {
            result.Uncertain("RoomVisibility.Incomplete");
            return;
        }

        if(matches) {
            result.Hide("RoomVisibility.Filter", BuiltInParameter.VIS_GRAPHICS_FILTERS, filter.Name);
        }
    }

    // SelectableInViewFilter по контракту SDK применяется только к элементам, уже отобранным по виду.
    private bool? IsSelectable(Room room, ViewPlan plan, VisibilityEvidence result, bool allowCollect) {
        if(!FilteredElementCollector.IsViewValidForElementIteration(plan.Document, plan.Id)) {
            result.Uncertain("RoomVisibility.Incomplete");
            return false;
        }

        var rooms = GetRoomIds(plan, allowCollect);
        if(rooms == null) {
            return null;
        }

        if(!rooms.Contains(room.Id.GetIdValue())) {
            result.Check(() => CheckPhaseFilter(room, plan, result));
            if(!result.Hidden) {
                result.Hide("RoomVisibility.NotFound");
            }

            return false;
        }

        using var selectable = new SelectableInViewFilter(plan.Document, plan.Id);
        return selectable.PassesFilter(room);
    }

    // За одно обращение к графике вида собирает кандидатов для всех помещений текущего сеанса.
    private HashSet<long>? GetRoomIds(ViewPlan plan, bool allowCollect) {
        long id = plan.Id.GetIdValue();
        bool temporary = plan.IsTemporaryHideIsolateActive() || plan.IsTemporaryViewPropertiesModeEnabled();
        if(temporary) {
            _roomsByPlan.Remove(id);
        } else if(_roomsByPlan.TryGetValue(id, out var saved)) {
            return saved;
        }

        if(!allowCollect) {
            return null;
        }

        using var elements = new FilteredElementCollector(plan.Document, plan.Id);
        var ids = elements
            .OfCategory(BuiltInCategory.OST_Rooms)
            .WhereElementIsNotElementType()
            .ToElementIds();
        var rooms = new HashSet<long>();
        foreach(var roomId in ids) {
            rooms.Add(roomId.GetIdValue());
        }

        if(!temporary) {
            _roomsByPlan[id] = rooms;
        }

        return rooms;
    }

    // Не приписывает фильтру стадий скрытие помещения, которое Revit фактически показывает.
    private static void CheckPhaseFilter(Room room, ViewPlan plan, VisibilityEvidence result) {
        var filterId = plan.GetParamValueOrDefault(BuiltInParameter.VIEW_PHASE_FILTER, ElementId.InvalidElementId);
        var phaseId = plan.GetParamValueOrDefault(BuiltInParameter.VIEW_PHASE, ElementId.InvalidElementId);
        if(plan.Document.GetElement(filterId) is PhaseFilter filter && phaseId != ElementId.InvalidElementId) {
            var status = room.GetPhaseStatus(phaseId);
            bool applicable = status is ElementOnPhaseStatus.New or ElementOnPhaseStatus.Existing
                or ElementOnPhaseStatus.Temporary or ElementOnPhaseStatus.Demolished;
            if(applicable && filter.GetPhaseStatusPresentation(status) == PhaseStatusPresentation.DontShow) {
                result.Hide("RoomVisibility.PhaseFilter", BuiltInParameter.VIEW_PHASE_FILTER, filter.Name);
            }
        }
    }
}

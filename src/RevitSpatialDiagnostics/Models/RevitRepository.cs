using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.SharedParams;
using dosymep.Revit;

using Rect = System.Windows.Rect;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Удерживает только исходный документ сеанса. Вызывается из контекста Revit.</summary>
internal sealed class RevitRepository {
    private readonly UIApplication _application;

    /// <summary>Фиксирует документ на весь срок работы окна.</summary>
    public RevitRepository(UIApplication application) {
        _application = application;
        Document = application.ActiveUIDocument.Document;
    }

    public Document Document { get; }
    public IntPtr MainWindowHandle => _application.MainWindowHandle;
    public UIDocument ActiveUiDocument => _application.ActiveUIDocument;
    public bool IsActive => Document.IsValidObject && Document.Equals(ActiveUiDocument?.Document);

    /// <summary>Считывает выделение, в том числе из спецификации, до смены вида.</summary>
    public HashSet<ElementId> GetSelection() {
        var ids = ActiveUiDocument
            .GetSelectedElements()
            .OfType<Room>()
            .Select(room => room.Id);
        return new HashSet<ElementId>(ids);
    }

    /// <summary>Получает все помещения документа без фильтра по текущему виду, площади или размещению.</summary>
    public IReadOnlyList<Room> GetRooms() {
        using var elements = new FilteredElementCollector(Document);
        return elements
            .OfCategory(BuiltInCategory.OST_Rooms)
            .WhereElementIsNotElementType()
            .OfType<Room>()
            .ToList();
    }

    /// <summary>Снимает идентификаторы открытых видов без активации и хранения объектов интерфейса.</summary>
    public HashSet<ElementId> GetOpenViewIds() {
        var ids = new HashSet<ElementId>();
        foreach(var window in ActiveUiDocument.GetOpenUIViews()) {
            using(window) {
                ids.Add(window.ViewId);
            }
        }

        return ids;
    }

    /// <summary>Собирает все планы уровня, в том числе с другой стадией и за пределами обрезки.</summary>
    public IEnumerable<ViewPlan> GetFloorPlans(Room room, IEnumerable<ElementId>? openViews) {
        if(openViews != null) {
            return openViews
                .Select(id => Document.GetElement(id))
                .OfType<ViewPlan>()
                .Where(plan => IsFloorPlan(plan, room));
        }

        using var views = new FilteredElementCollector(Document);
        return views
            .OfClass(typeof(ViewPlan))
            .Cast<ViewPlan>()
            .Where(plan => IsFloorPlan(plan, room))
            .ToList();
    }

    /// <summary>Проверяет тип и уровень плана заново при выполнении отложенной команды.</summary>
    public static bool IsFloorPlan(ViewPlan plan, Room room) {
        return !plan.IsTemplate && plan.ViewType == ViewType.FloorPlan && plan.GenLevel?.Id == room.LevelId;
    }

    /// <summary>Переводит границы обрезки в снимок без объектов Revit.</summary>
    public static PlanCrop? ReadCrop(ViewPlan plan) {
        if(!plan.CropBoxActive) {
            return PlanCrop.Unlimited;
        }

        using var manager = plan.GetCropRegionShapeManager();
        if(manager.Split && HasRegionOffsets(manager)) {
            // Сдвиги разделённых областей не входят в GetCropShape и искажают экранную проекцию.
            return null;
        }

        var regions = new List<IReadOnlyList<System.Windows.Point>>();
        foreach(var loop in manager.GetCropShape()) {
            using(loop) {
                var points = loop
                    .Select(curve => curve.GetEndPoint(0))
                    .Select(point => new System.Windows.Point(point.X, point.Y))
                    .ToList();
                if(points.Count < 3) {
                    return null;
                }

                regions.Add(points);
            }
        }

        return regions.Count > 0 ? new PlanCrop(regions) : null;
    }

    /// <summary>Определяет стадию помещения для списка и подбора планов.</summary>
    public static ElementId GetPhase(Room room) {
        var phase = room.GetParamValueOrDefault(BuiltInParameter.ROOM_PHASE_ID, ElementId.InvalidElementId);
        return phase == ElementId.InvalidElementId
            ? room.GetParamValueOrDefault(BuiltInParameter.ROOM_PHASE, ElementId.InvalidElementId)
            : phase;
    }

    /// <summary>Запоминает габариты, уровень и стадию для локального поиска после правки.</summary>
    public RoomFootprint GetFootprint(Room room) {
        long level = room.LevelId.GetIdValue();
        var phase = GetPhase(room);
        return new RoomFootprint(room.UniqueId, room.Id.GetIdValue(), level, phase.GetIdValue()) {
            Bounds = GetBounds(room)
        };
    }

    /// <summary>Выбирает только элементы, способные образовать новую границу помещения.</summary>
    public static bool CanBoundRoom(Element element) {
        if(element is ElementType || element.Category == null) {
            return false;
        }

        var category = element.Category.GetBuiltInCategory();
        if(category == BuiltInCategory.OST_RoomSeparationLines) {
            return true;
        }

        int flag = element.GetParamValueOrDefault(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING, -1);
        if(flag >= 0) {
            return flag != 0;
        }

        return element is RevitLinkInstance || category is BuiltInCategory.OST_Walls or BuiltInCategory.OST_StackedWalls
            or BuiltInCategory.OST_Columns or BuiltInCategory.OST_StructuralColumns
            or BuiltInCategory.OST_Floors or BuiltInCategory.OST_Roofs or BuiltInCategory.OST_Ceilings
            or BuiltInCategory.OST_Curtain_Systems or BuiltInCategory.OST_CurtainWallPanels
            or BuiltInCategory.OST_ShaftOpening or BuiltInCategory.OST_BuildingPad;
    }

    /// <summary>Разделитель привязан к плану. Для многоэтажных стен вместо уровня проверяется высота.</summary>
    public static long GetSeparationLevel(Element element) {
        if(element.Category?.GetBuiltInCategory() != BuiltInCategory.OST_RoomSeparationLines) {
            return -1;
        }

        if(element.LevelId.IsNotNull()) {
            return element.LevelId.GetIdValue();
        }

        var owner = element.Document.GetElement(element.OwnerViewId) as ViewPlan;
        return owner?.GenLevel?.Id.GetIdValue() ?? -1;
    }

    /// <summary>Габариты элемента в координатах модели не зависят от активного плана.</summary>
    public static RoomBounds? GetBounds(Element element) {
        try {
            using var box = element.GetBoundingBox();
            if(box != null && box.Enabled) {
                var min = box.Min;
                var max = box.Max;
                if(max.X >= min.X && max.Y >= min.Y && max.Z >= min.Z) {
                    var area = new Rect(min.X, min.Y, max.X - min.X, max.Y - min.Y);
                    return new RoomBounds(area, min.Z, max.Z);
                }
            }

            return element is CurveElement line ? GetCurveBounds(line) : null;
        } catch(Exception error) when(error is Autodesk.Revit.Exceptions.ApplicationException
                                      or InvalidOperationException or ArgumentException) {
            Trace.TraceWarning(error.Message);
            return null;
        }
    }

    /// <summary>Сохраняет идентичность помещения и значения полей списка до обращения к геометрии.</summary>
    public SpatialItem ReadItem(Room room, bool selected) {
        var phase = GetPhase(room);
        var parameter = SharedParamsConfig.Instance?.RoomSectionShortName;
        string section = parameter == null ? string.Empty : room.GetParamValueOrDefault(parameter, string.Empty);
        return new SpatialItem {
            Id = room.Id
                .GetIdValue()
                .ToString(),
            UniqueId = room.UniqueId,
            Number = room.Number ?? string.Empty,
            Name = room.GetParamValueOrDefault(BuiltInParameter.ROOM_NAME, string.Empty),
            Level = Document.GetElement(room.LevelId)?.Name ?? "—",
            Phase = Document.GetElement(phase)?.Name ?? "—",
            Section = string.IsNullOrWhiteSpace(section) ? "—" : section,
            IsSelectedInModel = selected
        };
    }

    // Для сдвинутых фрагментов нельзя обещать точное положение маркера на экране.
    private static bool HasRegionOffsets(ViewCropRegionShapeManager manager) {
        for(int i = 0; i < manager.NumberOfSplitRegions; i++) {
            var offset = manager.GetSplitRegionOffset(i);
            if(!offset.IsZeroLength()) {
                return true;
            }
        }

        return false;
    }

    // При отсутствии габаритов разделителя ограничиваем поиск точками его кривой.
    private static RoomBounds? GetCurveBounds(CurveElement line) {
        using var curve = line.GeometryCurve;
        if(curve?.IsBound != true) {
            return null;
        }

        var area = Rect.Empty;
        double bottom = double.MaxValue;
        double top = double.MinValue;
        foreach(var point in curve.Tessellate()) {
            area.Union(new System.Windows.Point(point.X, point.Y));
            bottom = Math.Min(bottom, point.Z);
            top = Math.Max(top, point.Z);
        }

        return area.IsEmpty ? null : new RoomBounds(area, bottom, top);
    }
}

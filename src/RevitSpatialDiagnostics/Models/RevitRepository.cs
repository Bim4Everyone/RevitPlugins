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
        var section = room.GetParamValueOrDefault(SharedParamsConfig.Instance.RoomSectionShortName, string.Empty);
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

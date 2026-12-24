using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.ProjectParams;
using dosymep.Revit.Geometry;

using RevitFinishing.Models.Finishing;

namespace RevitFinishing.Models;

/// <summary>Помещение и его отделка, найденная по пересечению или по расчётной точке.</summary>
internal class RoomElement {
    private readonly List<FinishingElement> _allFinishing = [];
    private string _roomFinishingType;

    /// <summary>Подготавливает геометрию помещения для определения принадлежности отделки.</summary>
    public RoomElement(Room room, bool isSelected) {
        RevitRoom = room;
        IsSelected = isSelected;
        Solid = GetRoomSolid(room);
        Bounds = GetRoomBounds(Solid);
    }

    public Room RevitRoom { get; }
    public bool IsSelected { get; }
    public string RoomFinishingType => _roomFinishingType ??= GetFinishingType(RevitRoom, IsSelected);
    public Solid Solid { get; }
    public Outline Bounds { get; }
    public IReadOnlyCollection<FinishingElement> AllFinishing => _allFinishing;

    /// <summary>Добавляет двустороннюю связь только для помещений, выбранных для записи.</summary>
    public void AddFinishingIfSelected(FinishingElement element) {
        if(!IsSelected) {
            return;
        }

        _allFinishing.Add(element);
        element.Rooms.Add(this);
    }

    /// <summary>Возвращает пересечения с телом помещения независимо от выбора для записи.</summary>
    public ICollection<ElementId> GetIntersectingIds(ICollection<ElementId> ids) {
        if(Solid == null || ids.Count == 0) {
            return [];
        }

        using var collector = new FilteredElementCollector(RevitRoom.Document, ids);
        using var boundsFilter = new BoundingBoxIntersectsFilter(Bounds);
        using var solidFilter = new ElementIntersectsSolidFilter(Solid);
        return collector
            .WherePasses(boundsFilter)
            .WherePasses(solidFilter)
            .ToElementIds();
    }

    // Для соседних помещений достаточно геометрии, ключ отделки у них может отсутствовать.
    private static string GetFinishingType(Room room, bool isSelected) {
        return isSelected ? room.GetParamValueString(ProjectParamsConfig.Instance.RoomFinishingType) : null;
    }

    // У неразмещённого помещения нет объёма для обоих этапов поиска.
    private static Solid GetRoomSolid(Room room) {
        return room.ClosedShell
            ?.OfType<Solid>()
            .FirstOrDefault(solid => solid.Faces.Size > 0);
    }

    // Переводит границы тела в систему координат документа.
    private static Outline GetRoomBounds(Solid solid) {
        if(solid == null) {
            return null;
        }

        var box = solid.GetBoundingBox();
        var bounds = box.TransformBoundingBox(box.Transform);
        return new Outline(bounds.Min, bounds.Max);
    }
}

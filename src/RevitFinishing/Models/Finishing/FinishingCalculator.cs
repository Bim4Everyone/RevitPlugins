using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace RevitFinishing.Models.Finishing;

/// <summary>Определяет принадлежность по всей стадии и готовит отделку выбранных помещений для записи.</summary>
internal class FinishingCalculator {
    private readonly List<RoomElement> _rooms;
    private readonly List<Element> _withoutRoom = [];
    private Dictionary<string, FinishingType> _roomsByFinishingType;

    /// <summary>Определяет участвующие экземпляры, не требуя заполненных ключей для проверки параметров.</summary>
    public FinishingCalculator(
        IEnumerable<Room> phaseRooms,
        IEnumerable<Room> selectedRooms,
        FinishingInProject finishings) {
        _rooms = GetRoomsWithGeometry(phaseRooms, selectedRooms);
        FinishingElements = AssignFinishing(finishings.AllFinishing);
    }

    public IList<FinishingElement> FinishingElements { get; }
    public IReadOnlyCollection<Element> WithoutRoom => _withoutRoom;

    // Для проверки параметров экземпляров достаточно геометрии, даже если у помещения нет ключа.
    public Dictionary<string, FinishingType> RoomsByFinishingType =>
        _roomsByFinishingType ??= GroupRoomsByFinishingType(_rooms);

    // Сопоставляет две выборки по идентификатору, сохраняя геометрию соседних помещений.
    private static List<RoomElement> GetRoomsWithGeometry(
        IEnumerable<Room> phaseRooms,
        IEnumerable<Room> selectedRooms) {
        var selectedIds = selectedRooms
            .Select(room => room.Id)
            .ToHashSet();
        var rooms = new List<RoomElement>();
        foreach(var room in phaseRooms) {
            var candidate = new RoomElement(room, selectedIds.Contains(room.Id));
            if(candidate.Solid != null) {
                rooms.Add(candidate);
            }
        }

        return rooms;
    }

    // Любое пересечение на стадии исключает поиск по точке, даже если помещение не выбрано.
    private IList<FinishingElement> AssignFinishing(IEnumerable<FinishingElement> elements) {
        var byId = elements
            .GroupBy(element => element.RevitElement.Id)
            .ToDictionary(group => group.Key, group => group.First());
        foreach(var element in byId.Values) {
            element.Rooms = [];
        }

        var ids = byId.Keys.ToList();
        var withoutIntersections = ids.ToHashSet();
        foreach(var room in _rooms) {
            foreach(var id in room.GetIntersectingIds(ids)) {
                withoutIntersections.Remove(id);
                room.AddFinishingIfSelected(byId[id]);
            }
        }

        if(withoutIntersections.Count > 0) {
            var search = new RoomPointSearch(_rooms);
            foreach(var id in withoutIntersections) {
                var element = byId[id];
                var nearest = _rooms.Count == 0 ? null : search.FindRoom(element.RevitElement);
                if(nearest == null) {
                    _withoutRoom.Add(element.RevitElement);
                } else {
                    nearest.AddFinishingIfSelected(element);
                }
            }
        }

        return byId.Values
            .Where(element => element.Rooms.Count > 0)
            .ToList();
    }

    // Исключает соседние помещения из сводных имён, номеров и расчёта порядка типоразмеров.
    private static Dictionary<string, FinishingType> GroupRoomsByFinishingType(IEnumerable<RoomElement> rooms) {
        return rooms
            .Where(room => room.IsSelected)
            .GroupBy(room => room.RoomFinishingType)
            .ToDictionary(group => group.Key, group => new FinishingType(group));
    }
}

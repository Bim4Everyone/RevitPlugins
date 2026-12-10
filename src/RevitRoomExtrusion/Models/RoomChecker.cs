using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace RevitRoomExtrusion.Models;

internal class RoomChecker(RevitRepository revitRepository) {
    /// <summary>Проверяет исходный выбор после размещения и учитывает фактический результат построения.</summary>
    public IList<(Room Room, RoomWarning Warning)> GetWarnings(
        IReadOnlyCollection<Room> rooms, IReadOnlyDictionary<ElementId, RoomWarning> buildWarnings) {
        using var options = new SpatialElementBoundaryOptions();
        var warnings = new List<(Room, RoomWarning)>();
        foreach(var room in rooms) {
            var warning = GetWarning(room, buildWarnings, options);
            if(warning.HasValue) {
                warnings.Add((room, warning.Value));
            }
        }
        return warnings;
    }

    // Сохраняет причины для неразмещённых, неокружённых и избыточных помещений.
    private RoomWarning? GetWarning(
        Room room, IReadOnlyDictionary<ElementId, RoomWarning> buildWarnings, SpatialElementBoundaryOptions options) {
        if(room.Location is not LocationPoint) {
            return RoomWarning.NotPlaced;
        }
        if(room.Area == 0) {
            return room.GetBoundarySegments(options)?.Count > 0 ? RoomWarning.RedundantError : RoomWarning.NotEnclosed;
        }
        if(buildWarnings.TryGetValue(room.Id, out var warning)) {
            return warning;
        }
        var curves = room.GetBoundarySegments(options)?.SelectMany(loop => loop).Select(segment => segment.GetCurve());
        return curves != null && revitRepository.GetEqualCurves(curves.ToList()).Any()
            ? RoomWarning.IntersectBoundary
            : null;
    }
}

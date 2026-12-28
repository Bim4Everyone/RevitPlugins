using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Revit;

namespace RevitFinishing.Models.Finishing;

/// <summary>Поиск помещения по точке стены с допуском в плане, пола и потолка — по высоте.</summary>
internal class RoomPointSearch(IReadOnlyCollection<RoomElement> rooms) {
    private const double _wallPlanMillimeters = 50;
    private const double _verticalMillimeters = 500;
    private const double _roundingErrorFeet = 1e-9;
    private readonly IReadOnlyCollection<RoomElement> _rooms = rooms;
    private readonly ILookup<ElementId, RoomElement> _byLevel = GroupByLevel(rooms);
    private readonly double _wallPlanDistance = GetMaxDistance(_wallPlanMillimeters);
    private readonly double _verticalDistance = GetMaxDistance(_verticalMillimeters);

    /// <summary>Отдаёт приоритет попаданию в помещение, затем близости к его боковым граням.</summary>
    public RoomElement FindRoom(Element element) {
        var point = FinishingPoint.Create(element);
        if(point == null) {
            return null;
        }

        bool isWall = element is Wall;
        var candidates = GetCandidates(element.LevelId, point.CheckInPlan);
        var inside = new List<RoomElement>();
        var nearby = new List<RoomElement>();
        foreach(var room in candidates) {
            if(!IsWithinBounds(room.Bounds, point.Position, isWall)) {
                continue;
            }

            var checkPoint = GetCheckPoint(room, point);
            bool contains = room.RevitRoom.IsPointInRoom(checkPoint);
            bool insideVolume = ReferenceEquals(checkPoint, point.Position)
                ? contains
                : room.RevitRoom.IsPointInRoom(point.Position);
            if(!insideVolume && !IsWithinDistance(room.Solid, point.Position, isWall)) {
                continue;
            }

            if(contains) {
                inside.Add(room);
            } else {
                nearby.Add(room);
            }
        }

        var matches = inside.Count > 0 ? inside : nearby;
        if(matches.Count <= 1) {
            return matches.FirstOrDefault();
        }

        return matches
            .OrderBy(room => GetBoundaryDistance(room, point))
            .ThenBy(room => room.RevitRoom.Id.GetIdValue())
            .First();
    }

    // Переводит заданный предел в футы с поправкой на округление при вычитании координат.
    private static double GetMaxDistance(double millimeters) {
        return UnitUtils.ConvertToInternalUnits(millimeters, UnitTypeId.Millimeters) + _roundingErrorFeet;
    }

    // У стен расширяет габариты только в плане, у полов и потолков только по высоте.
    private bool IsWithinBounds(Outline bounds, XYZ position, bool isWall) {
        double plan = isWall ? _wallPlanDistance : 0;
        double height = isWall ? 0 : _verticalDistance;
        var min = bounds.MinimumPoint;
        var max = bounds.MaximumPoint;
        return position.X >= min.X - plan && position.X <= max.X + plan
            && position.Y >= min.Y - plan && position.Y <= max.Y + plan
            && position.Z >= min.Z - height && position.Z <= max.Z + height;
    }

    // Индекс содержит только помещения, переданные в текущий расчёт.
    private static ILookup<ElementId, RoomElement> GroupByLevel(IEnumerable<RoomElement> rooms) {
        return rooms.ToLookup(room => room.RevitRoom.LevelId);
    }

    // Для пола и дуговой стены использует помещения своего уровня, когда они есть в выборке.
    private IEnumerable<RoomElement> GetCandidates(ElementId levelId, bool checkInPlan) {
        if(checkInPlan && levelId != ElementId.InvalidElementId && _byLevel.Contains(levelId)) {
            return _byLevel[levelId];
        }

        return _rooms;
    }

    // Высота точки помещения используется только для проверки в плане и сравнения кандидатов.
    private static XYZ GetCheckPoint(RoomElement room, FinishingPoint point) {
        if(point.CheckInPlan && room.RevitRoom.Location is LocationPoint location) {
            return new XYZ(point.Position.X, point.Position.Y, location.Point.Z);
        }

        return point.Position;
    }

    // Для стен проверяет грани и рёбра на отметке исходной точки.
    private bool IsWithinDistance(Solid solid, XYZ position, bool isWall) {
        if(!isWall) {
            return IsWithinHeight(solid, position);
        }

        foreach(Face face in solid.Faces) {
            using var projection = GetProjection(face, position);
            if(IsWithinPlan(position, projection?.XYZPoint)) {
                return true;
            }
        }

        foreach(Edge edge in solid.Edges) {
            using var curve = edge.AsCurve();
            if(IsEdgeWithinPlan(curve, position)) {
                return true;
            }
        }

        return false;
    }

    // Исключает смещение по высоте и ограничивает расстояние по диагонали в плане.
    private bool IsWithinPlan(XYZ position, XYZ nearest) {
        return nearest != null && Math.Abs(position.Z - nearest.Z) <= _roundingErrorFeet
            && position.DistanceTo(nearest) <= _wallPlanDistance;
    }

    // Если проекция на дугу неоднозначна, проверяет концы ребра.
    private bool IsEdgeWithinPlan(Curve curve, XYZ position) {
        try {
            using var projection = curve.Project(position);
            if(IsWithinPlan(position, projection?.XYZPoint)) {
                return true;
            }
        } catch(Autodesk.Revit.Exceptions.InvalidOperationException) {
            // Например, точка совпала с центром дуги.
        }

        return IsWithinPlan(position, curve.GetEndPoint(0)) || IsWithinPlan(position, curve.GetEndPoint(1));
    }

    // Вертикаль сохраняет X и Y точки пола или потолка, в том числе под наклонной гранью.
    private bool IsWithinHeight(Solid solid, XYZ position) {
        using var vertical = Line.CreateUnbound(position, XYZ.BasisZ);
        foreach(Face face in solid.Faces) {
            if(IntersectsWithinHeight(face, vertical, position.Z)) {
                return true;
            }
        }

        return false;
    }

    // Учитывает все пересечения вертикали с ограниченной гранью помещения.
    private bool IntersectsWithinHeight(Face face, Line vertical, double height) {
        try {
            var comparison = face.Intersect(vertical, out var results);
            using var intersections = results;
            if(comparison != SetComparisonResult.Overlap || intersections == null) {
                return false;
            }

            return intersections
                .Cast<IntersectionResult>()
                .Any(hit => Math.Abs(hit.XYZPoint.Z - height) <= _verticalDistance);
        } catch(Autodesk.Revit.Exceptions.InvalidOperationException) {
            return false;
        }
    }

    // У помещения без вертикальных плоских граней учитывает все грани, включая криволинейные.
    private static IEnumerable<Face> GetSideFaces(Solid solid) {
        const double verticalTolerance = 0.01;
        var sides = solid.Faces
            .OfType<PlanarFace>()
            .Where(face => Math.Abs(face.FaceNormal.Z) < verticalTolerance)
            .ToList();
        return sides.Count > 0 ? sides : solid.Faces.Cast<Face>();
    }

    // Неопределённая проекция на отдельную грань не исключает проверку остальных граней и рёбер.
    private static IntersectionResult GetProjection(Face face, XYZ position) {
        try {
            return face.Project(position);
        } catch(Autodesk.Revit.Exceptions.InvalidOperationException) {
            return null;
        }
    }

    // Как в режиме АР, сначала сравнивает боковые грани, затем контур в плане и центр помещения.
    private static double GetBoundaryDistance(RoomElement room, FinishingPoint point) {
        var position = GetCheckPoint(room, point);
        double distance = double.PositiveInfinity;
        foreach(var face in GetSideFaces(room.Solid)) {
            var nearest = GetProjection(face, position)?.XYZPoint;
            if(nearest == null) {
                continue;
            }

            if(point.CheckInPlan) {
                nearest = new XYZ(nearest.X, nearest.Y, position.Z);
            }

            distance = Math.Min(distance, position.DistanceTo(nearest));
        }

        if(!double.IsPositiveInfinity(distance)) {
            return distance;
        }

        return GetPlanDistance(room, position) ?? position.DistanceTo(room.Solid.ComputeCentroid());
    }

    // Сравнивает границы на их собственной отметке, если нет проекции на боковые грани.
    private static double? GetPlanDistance(RoomElement room, XYZ position) {
        using var options = new SpatialElementBoundaryOptions();
        var loops = room.RevitRoom.GetBoundarySegments(options);
        if(loops == null) {
            return null;
        }

        double distance = double.PositiveInfinity;
        foreach(var segment in loops.SelectMany(loop => loop)) {
            using var curve = segment.GetCurve();
            var point = new XYZ(position.X, position.Y, curve.GetEndPoint(0).Z);
            distance = Math.Min(distance, GetCurveDistance(curve, point));
        }

        return double.IsPositiveInfinity(distance) ? null : distance;
    }

    // В центре дуги Revit не определяет проекцию, поэтому проверяет концы ограниченной кривой.
    private static double GetCurveDistance(Curve curve, XYZ point) {
        try {
            return curve.Distance(point);
        } catch(Autodesk.Revit.Exceptions.InvalidOperationException) {
            double start = point.DistanceTo(curve.GetEndPoint(0));
            double end = point.DistanceTo(curve.GetEndPoint(1));
            return Math.Min(start, end);
        }
    }
}

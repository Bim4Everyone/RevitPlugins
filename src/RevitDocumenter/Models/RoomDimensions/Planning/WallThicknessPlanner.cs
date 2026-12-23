using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitDocumenter.Models.RoomDimensions.Contours;
using RevitDocumenter.Models.RoomDimensions.Geometry;

namespace RevitDocumenter.Models.RoomDimensions.Planning;

/// <summary>
/// Добавляет толщину общей стены по реальным боковым граням. По возможности использует готовый общий ряд.
/// </summary>
internal static class WallThicknessPlanner {
    internal sealed class WallFace {
        public WallFace(Reference reference, Point2D origin, Point2D normal, Func<Point2D, bool> containsOnSection) {
            Reference = reference;
            Origin = origin;
            Normal = normal;
            ContainsOnSection = containsOnSection;
        }

        public Reference Reference { get; }
        public Point2D Origin { get; }
        public Point2D Normal { get; }
        public Func<Point2D, bool> ContainsOnSection { get; }
    }

    private sealed class Boundary {
        public Boundary(RoomRunResult room, int roomIndex, ContourLoop loop, ContourLine parent, ContourLine line) {
            Room = room;
            RoomIndex = roomIndex;
            Loop = loop;
            Parent = parent;
            Line = line;
        }

        public RoomRunResult Room { get; }
        public int RoomIndex { get; }
        public ContourLoop Loop { get; }
        public ContourLine Parent { get; }
        public ContourLine Line { get; }
    }

    private sealed class SharedWall {
        public SharedWall(Boundary left, Boundary right, WallFace leftFace, WallFace rightFace,
            Point2D direction, double from, double to) {
            Left = left;
            Right = right;
            LeftFace = leftFace;
            RightFace = rightFace;
            Direction = direction;
            From = from;
            To = to;
            LeftCoordinate = leftFace.Origin.Dot(direction);
            RightCoordinate = rightFace.Origin.Dot(direction);
        }

        public Boundary Left { get; }
        public Boundary Right { get; }
        public WallFace LeftFace { get; }
        public WallFace RightFace { get; }
        public Point2D Direction { get; }
        public double From { get; }
        public double To { get; }
        public double LeftCoordinate { get; }
        public double RightCoordinate { get; }
        public ElementId Id => Left.Line.SourceId;
        public double Tolerance => Math.Min(Left.Room.PlanningOptions.CoordinateTolerance,
            Right.Room.PlanningOptions.CoordinateTolerance);

        public bool Contains(double position) {
            if(position <= From + Tolerance || position >= To - Tolerance) {
                return false;
            }
            var alongWall = Direction.PerpendicularLeft() * position;
            var options = Left.Room.PlanningOptions;
            var center = Direction * ((LeftCoordinate + RightCoordinate) / 2) + alongWall;
            if(options.Openings.Any(o => o.WallId == Id && o.Contains(center, Tolerance))) {
                return options.AllowDimensionsInOpenings;
            }
            return LeftFace.ContainsOnSection(Direction * LeftCoordinate + alongWall)
                   && RightFace.ContainsOnSection(Direction * RightCoordinate + alongWall);
        }
    }

    private const double _directionTolerance = 1e-6;
    private const double _alignmentShiftRatio = 0.5;
    private const int _nativeAttempts = 6;
    private const int _maxStationDivisions = 64;
    private static readonly double[] _wallStations = [0.5, 0.25, 0.75, 0.125, 0.875, 0.375, 0.625];

    internal static double? GetSectionElevation(double? cutZ, double lowerZ, double upperZ) {
        // Маячковая перегородка может отображаться целиком ниже секущей плоскости вида.
        if(cutZ is double cut && cut >= upperZ && upperZ > lowerZ) {
            return lowerZ + (upperZ - lowerZ) / 2;
        }
        return cutZ;
    }

    public static void Place(IReadOnlyList<RoomRunResult> rooms,
        Func<ElementId, IReadOnlyList<WallFace>> getWallFaces,
        Func<RoomRunResult, VirtualDimension, bool> tryCreate,
        Func<VirtualDimension, Point2D, bool> tryMoveLeader = null) {
        var boundaries = rooms.SelectMany((room, index) => GetBoundaries(room, index)).GroupBy(b => b.Line.SourceId);
        var shapes = rooms.ToDictionary(room => room, room => new ContourDimensionPlanner.RoomShape(room.Contour));
        var represented = new List<SharedWall>();
        var standalone = new List<(SharedWall Wall, VirtualDimension Dimension)>();
        foreach(var wall in boundaries.Where(g => g.Select(b => b.RoomIndex).Distinct().Skip(1).Any())) {
            var faces = getWallFaces(wall.Key);
            if(faces.Count < 2) {
                continue;
            }
            var pairs = GetSharedWalls(wall.ToList(), faces).GroupBy(pair => (
                Math.Min(pair.Left.RoomIndex, pair.Right.RoomIndex),
                Math.Max(pair.Left.RoomIndex, pair.Right.RoomIndex)));
            foreach(var pair in pairs) {
                var sections = pair.Where(w => !represented.Any(existing => SameWallRun(w, existing)))
                    .OrderByDescending(w => w.To - w.From).ToList();
                if(sections.Count == 0) {
                    continue;
                }
                var placed = sections.FirstOrDefault(w => TryPlace(w, rooms, shapes, tryCreate, standalone));
                if(placed != null) {
                    represented.Add(placed);
                } else {
                    sections[0].Left.Room.PlanningLog.Add($"Толщина стены {wall.Key}: свободное положение не найдено");
                }
            }
        }
        // Сначала размещаем все толщины, чтобы перенос полки не менял выбранные сечения соседних стен.
        if(tryMoveLeader != null) {
            var neighbors = rooms.SelectMany(r => r.Dimensions.Select(d => (d, r.PlanningOptions)))
                .ToDictionary(item => item.d, item => item.PlanningOptions);
            foreach(var (wall, dimension) in standalone) {
                TryAlignRows(wall, dimension, shapes, neighbors, tryMoveLeader);
            }
        }
    }

    private static bool SameWallRun(SharedWall first, SharedWall second) {
        double tolerance = Math.Min(first.Tolerance, second.Tolerance);
        return first.Direction.DistanceTo(second.Direction) <= _directionTolerance
               && Math.Abs(first.Left.Line.Z - second.Left.Line.Z) <= tolerance
               && Math.Abs(first.LeftCoordinate - second.LeftCoordinate) <= tolerance
               && Math.Abs(first.RightCoordinate - second.RightCoordinate) <= tolerance
               && (first.Id == second.Id
                   || Math.Max(first.From, second.From) <= Math.Min(first.To, second.To) + tolerance);
    }

    private static IEnumerable<Boundary> GetBoundaries(RoomRunResult room, int index) {
        foreach(var loop in room.Contour.Loops) {
            foreach(var parent in loop.Lines) {
                foreach(var line in parent.MergedParts ?? [parent]) {
                    if(!line.IsArc && line.SourceId != null && line.SourceId != ElementId.InvalidElementId
                       && (line.LinkSourceId is null || line.LinkSourceId == ElementId.InvalidElementId)
                       && !room.Contour.IgnoredSourceIds.Contains(line.SourceId)) {
                        yield return new Boundary(room, index, loop, parent, line);
                    }
                }
            }
        }
    }

    private static IEnumerable<SharedWall> GetSharedWalls(
        IReadOnlyList<Boundary> boundaries, IReadOnlyList<WallFace> faces) {
        var sides = boundaries.Select(b => (Boundary: b, Face: faces
            .Where(f => f.Normal.Dot(b.Line.InwardNormal) > 1 - _directionTolerance)
            .OrderBy(f => Math.Abs((f.Origin - b.Line.Segment.Midpoint).Dot(f.Normal))).FirstOrDefault()))
            .Where(side => side.Face != null).ToList();
        for(int i = 0; i < sides.Count; i++) {
            var a = sides[i];
            var direction = ContourDimensionPlanner.Canonical(a.Face.Normal);
            var tangent = direction.PerpendicularLeft();
            var aBounds = Bounds(a.Boundary.Line, tangent);
            foreach(var b in sides.Skip(i + 1)) {
                double tolerance = Math.Min(a.Boundary.Room.PlanningOptions.CoordinateTolerance,
                    b.Boundary.Room.PlanningOptions.CoordinateTolerance);
                if(a.Boundary.Room == b.Boundary.Room || a.Face.Normal.Dot(b.Face.Normal) >= -1 + _directionTolerance
                   || Math.Abs(a.Boundary.Line.Z - b.Boundary.Line.Z) > tolerance) {
                    continue;
                }
                var bBounds = Bounds(b.Boundary.Line, tangent);
                double from = Math.Max(aBounds.Min, bBounds.Min);
                double to = Math.Min(aBounds.Max, bBounds.Max);
                var left = a.Face.Normal.Dot(direction) < 0 ? a : b;
                var right = a.Face.Normal.Dot(direction) < 0 ? b : a;
                if(to - from > 2 * tolerance && (right.Face.Origin - left.Face.Origin).Dot(direction) > tolerance) {
                    yield return new SharedWall(
                        left.Boundary, right.Boundary, left.Face, right.Face, direction, from, to);
                }
            }
        }
    }

    private static (double Min, double Max) Bounds(ContourLine line, Point2D tangent) {
        double start = line.Segment.Start.Dot(tangent);
        double end = line.Segment.End.Dot(tangent);
        return (Math.Min(start, end), Math.Max(start, end));
    }

    private static bool TryPlace(SharedWall wall, IReadOnlyList<RoomRunResult> rooms,
        IReadOnlyDictionary<RoomRunResult, ContourDimensionPlanner.RoomShape> shapes,
        Func<RoomRunResult, VirtualDimension, bool> tryCreate,
        List<(SharedWall Wall, VirtualDimension Dimension)> standalone) {
        var left = wall.Left.Room;
        var right = wall.Right.Room;
        var candidates = new List<(RoomRunResult Room, VirtualDimension Dimension, VirtualDimension Left,
            VirtualDimension Right, TextConflictCounter.ThicknessPlacement Placement)>();
        var neighbors = rooms.SelectMany(room => room.Dimensions.Select(d => (Dimension: d, room.PlanningOptions)))
            .ToDictionary(item => item.Dimension, item => item.PlanningOptions);
        var extensions = new Dictionary<VirtualDimension, TextOffset>();
        var leftRows = GetRows(wall.Left, wall.Direction, wall.LeftCoordinate, wall.Tolerance, isLeft: true).ToList();
        var rightRows = GetRows(wall.Right, wall.Direction, wall.RightCoordinate, wall.Tolerance, isLeft: false)
            .ToList();
        if(left.Contour.RoomType.DimensionTypeName == right.Contour.RoomType.DimensionTypeName) {
            foreach(var a in leftRows) {
                var b = rightRows.FirstOrDefault(d => Math.Abs(d.LinePosition - a.LinePosition) <= wall.Tolerance);
                if(b != null && wall.Contains(a.LinePosition)) {
                    AddCandidates(a.LinePosition, a, b);
                }
            }
        }
        foreach(var row in leftRows.Where(d => wall.Contains(d.LinePosition))) {
            AddCandidates(row.LinePosition, row, null);
        }
        foreach(var row in rightRows.Where(d => wall.Contains(d.LinePosition))) {
            AddCandidates(row.LinePosition, null, row);
        }
        var rows = leftRows.Concat(rightRows).Select(d => d.LinePosition);
        double span = wall.To - wall.From;
        var positions = rows.Concat(_wallStations.Select(fraction => wall.From + fraction * span)).Distinct().ToList();
        var stations = positions.Where(wall.Contains).ToList();
        foreach(double position in stations) {
            AddCandidates(position, null, null);
        }
        // Проём может занять штатные сечения. Проверяем промежуточные и оставляем варианты на случай отказа Revit.
        if(candidates.Count == 0 && stations.Count < positions.Count) {
            for(int divisions = 16;
                divisions <= _maxStationDivisions && candidates.Count < _nativeAttempts;
                divisions *= 2) {
                for(int i = 1; i < divisions; i += 2) {
                    double position = wall.From + span * i / divisions;
                    if(wall.Contains(position)) {
                        stations.Add(position);
                        AddCandidates(position, null, null);
                    }
                }
            }
        }
        // Если все выноски задевают дугу, ищем чуть дальше по обе стороны стены.
        // Сохраняем исходные варианты на случай, если Revit отклонит новые.
        bool extend = candidates.Count > 0
                      && candidates.All(c => c.Left is null && c.Right is null && c.Placement.CrossesArc);
        if(extend) {
            foreach(double position in stations) {
                AddCandidates(position, null, null, extendSearch: true);
            }
        }
        // Прямое продолжение заменяет отдельную выноску, сохраняя приоритет уже подобранного ряда.
        bool separateWithoutCrossing = candidates.Any(c =>
            c.Left is null && c.Right is null && c.Placement.Offset.Leader && !c.Placement.CrossesLines);
        var ranked = candidates.OrderBy(c => extend && c.Placement.CrossesArc)
            .ThenBy(c => c.Placement.CrossesLines || !c.Placement.Offset.Leader && !separateWithoutCrossing)
            .ThenBy(c => (c.Left is null ? 1 : 0) + (c.Right is null ? 1 : 0))
            .ThenBy(c => c.Placement.CrossesArc)
            .ThenByDescending(c => c.Placement.Aligned)
            .ThenBy(c => c.Placement.Offset.Leader).ThenBy(c => c.Placement.Cost);
        bool hasStandalone = candidates.Any(c => c.Left is null && c.Right is null);
        int attempts = 0;
        int preferredAttempts = 0;
        bool hasLeader = candidates.Any(c => c.Left is null && c.Right is null && c.Placement.Offset.Leader);
        foreach(var candidate in ranked) {
            var (room, dimension, a, b, placement) = candidate;
            var offset = placement.Offset;
            if(attempts >= _nativeAttempts) {
                break;
            }
            // Оставляем попытки для отдельной толщины с выноской при ограничениях типоразмера Revit.
            bool usesRow = a != null || b != null;
            if(hasStandalone && usesRow && preferredAttempts++ >= _nativeAttempts / 2) {
                continue;
            }
            if(attempts == _nativeAttempts - 1
               && ((!offset.Leader && hasLeader) || (extend && !placement.CrossesArc))) {
                continue;
            }
            dimension.Id = room.Dimensions.Select(d => d.Id).DefaultIfEmpty(-1).Max() + 1;
            // Прямой вынос не должен менять состав цепочки. Пробуем его после выбора ряда,
            // сохраняя следующую попытку для ломаной выноски того же размера.
            if(attempts < _nativeAttempts - 1 && extensions.TryGetValue(dimension, out var direct)
               && TryOffset(direct)) {
                offset = direct;
            } else if(!TryOffset(offset)) {
                continue;
            }

            bool TryOffset(TextOffset candidateOffset) {
                extensions.Remove(dimension);
                dimension.TextOffsets[dimension.WallThicknessSegment.Value] = candidateOffset;
                if(tryCreate(room, dimension)) {
                    return true;
                }
                if(attempts++ == 0) {
                    string error = dimension.Error ?? dimension.TextIssues.FirstOrDefault() ?? dimension.Status;
                    room.PlanningLog.Add($"Толщина стены {wall.Id}: Revit отклонил пробный размер ({error})");
                }
                return false;
            }

            if(a != null) {
                left.Dimensions.Remove(a);
            }
            if(b != null) {
                right.Dimensions.Remove(b);
            }
            room.Dimensions.Add(dimension);
            if(!usesRow && offset.Leader) {
                standalone.Add((wall, dimension));
            }
            string kind = usesRow ? "общая цепочка" : "отдельный размер";
            string note = placement.Aligned ? ", текст выровнен с проёмом"
                : offset.Leader && placement.CrossesArc ? ", выноска пересекает дугу двери" : "";
            room.PlanningLog.Add($"Толщина стены {wall.Id}: {kind}, {offset.Mode}{note}");
            return true;
        }
        return false;

        void AddCandidates(double position, VirtualDimension a, VirtualDimension b, bool extendSearch = false) {
            var dimension = CreatePlan(wall, position, a, b);
            if(!left.PlanningOptions.AllowDimensionsInOpenings
               && ContourDimensionPlanner.HitsOpening(dimension, position, left.PlanningOptions)) {
                return;
            }
            if(a != null) {
                neighbors.Remove(a);
            }
            if(b != null) {
                neighbors.Remove(b);
            }
            foreach(var side in new[] { (Room: left, Sign: -1), (Room: right, Sign: 1) }) {
                var owner = a != null ? left : b != null ? right : side.Room;
                var placement = TextConflictCounter.FindWallThicknessTextPlacement(dimension, side.Sign,
                    shapes[side.Room].ContainsShape, owner.PlanningOptions, neighbors, side.Room.PlanningOptions,
                    out var straight, extendSearch: extendSearch);
                if(straight != null && (a != null || b != null)) {
                    extensions[dimension] = straight;
                } else if(straight != null) {
                    var direct = new TextConflictCounter.ThicknessPlacement(straight, false, Math.Abs(straight.Along));
                    candidates.Add((owner, dimension, a, b, direct));
                }
                if(placement != null) {
                    candidates.Add((owner, dimension, a, b, placement));
                }
            }
            if(a != null) {
                neighbors.Add(a, left.PlanningOptions);
            }
            if(b != null) {
                neighbors.Add(b, right.PlanningOptions);
            }
        }
    }

    private static void TryAlignRows(SharedWall wall, VirtualDimension thickness,
        IReadOnlyDictionary<RoomRunResult, ContourDimensionPlanner.RoomShape> shapes,
        IReadOnlyDictionary<VirtualDimension, PlanningOptions> neighbors,
        Func<VirtualDimension, Point2D, bool> tryMoveLeader) {
        double position = thickness.LinePosition;
        var left = GetRows(wall.Left, wall.Direction, wall.LeftCoordinate, wall.Tolerance, isLeft: true)
            .FirstOrDefault(d => d.LinePosition > wall.From + wall.Tolerance
                                 && d.LinePosition < wall.To - wall.Tolerance
                                 && CanMove(d, wall.Left.Room) && !wall.Contains(d.LinePosition));
        if(left is null) {
            return;
        }
        var right = GetRows(wall.Right, wall.Direction, wall.RightCoordinate, wall.Tolerance, isLeft: false)
            .FirstOrDefault(d => Math.Abs(d.LinePosition - left.LinePosition) <= wall.Tolerance
                                 && CanMove(d, wall.Right.Room));
        if(right is null) {
            return;
        }
        var leftRoom = wall.Left.Room;
        var rightRoom = wall.Right.Room;
        var leftProblems = GetProblems(leftRoom);
        var rightProblems = GetProblems(rightRoom);
        double leftPosition = left.LinePosition;
        double rightPosition = right.LinePosition;
        var original = thickness.TextOffsets[0];
        bool aligned = false;
        try {
            left.LinePosition = right.LinePosition = position;
            foreach(var side in new[] { (Room: leftRoom, Sign: -1), (Room: rightRoom, Sign: 1) }) {
                var obstacles = side.Room.PlanningOptions;
                var placement = TextConflictCounter.FindWallThicknessTextPlacement(thickness, side.Sign,
                    shapes[side.Room].ContainsShape, neighbors[thickness], neighbors, obstacles, out _);
                if(placement is null || !TextConflictCounter.IsThicknessLeaderClear(
                        thickness, placement.Offset, neighbors, obstacles)) {
                    continue;
                }
                thickness.TextOffsets[0] = placement.Offset;
                if(!GetProblems(leftRoom).IsSubsetOf(leftProblems) || !GetProblems(rightRoom).IsSubsetOf(rightProblems)
                   || new[] { left, right }.Any(d => TextConflictCounter.FindConflict(
                       d, position, neighbors.Keys, neighbors[d], other => neighbors[other]) != null)) {
                    continue;
                }
                var delta = thickness.Direction * (placement.Offset.Along - original.Along)
                            + thickness.Perpendicular * (placement.Offset.Across - original.Across);
                if(tryMoveLeader(thickness, delta)) {
                    aligned = true;
                    leftRoom.PlanningLog.Add($"Толщина стены {wall.Id}: соседние размерные линии совмещены с толщиной");
                    return;
                }
            }
        } finally {
            if(!aligned) {
                left.LinePosition = leftPosition;
                right.LinePosition = rightPosition;
                thickness.TextOffsets[0] = original;
            }
        }

        bool CanMove(VirtualDimension row, RoomRunResult room) {
            var options = room.PlanningOptions;
            double shift = Math.Abs(position - row.LinePosition);
            double minimumOffset = options.Offset - shift;
            return row.Kind == "Contour" && row.Anchors.Count == 2 && row.Status is null && row.TextOffsets.Count == 0
                   && shift > wall.Tolerance && shift <= options.TextSize * _alignmentShiftRatio
                   && minimumOffset > options.CoordinateTolerance
                   && row.Anchors.All(a => a.WitnessLength(position) <= options.MaxWitnessLine)
                   && !ContourDimensionPlanner.MovesTextAcrossIgnoredWall(row, position, options)
                   && ContourDimensionPlanner.IsLocalChainPositionValid(shapes[room], row, position,
                       room.Dimensions, options, minimumOffset: minimumOffset);
        }

        HashSet<(VirtualDimension Dimension, int Segment)> GetProblems(RoomRunResult room) {
            return TextConflictCounter.GetLayoutProblems(room.Dimensions, shapes[room].ContainsShape,
                room.PlanningOptions);
        }
    }

    private static IEnumerable<VirtualDimension> GetRows(Boundary side, Point2D direction, double coordinate,
        double tolerance, bool isLeft) {
        return side.Room.Dimensions.Where(d => !d.InvolvesInner && (d.Kind == "Contour" || d.Kind == "Chain")
            && d.Direction.DistanceTo(direction) <= _directionTolerance
            && Matches(isLeft ? d.Anchors.Last() : d.Anchors[0]));

        bool Matches(DimensionAnchor anchor) {
            return anchor.LoopIndex == side.Loop.Index && anchor.ElementIndex == side.Parent.Index
                   && Math.Abs(anchor.Coordinate - coordinate) <= tolerance;
        }
    }

    private static VirtualDimension CreatePlan(
        SharedWall wall, double position, VirtualDimension left, VirtualDimension right) {
        int segment = left?.Anchors.Count - 1 ?? 0;
        var low = new DimensionAnchor(wall.LeftFace.Reference, wall.LeftCoordinate, wall.Left.Loop.Index,
            wall.Left.Parent.Index, wall.From, wall.To);
        var high = new DimensionAnchor(wall.RightFace.Reference, wall.RightCoordinate, wall.Right.Loop.Index,
            wall.Right.Parent.Index, wall.From, wall.To);
        var dimension = new VirtualDimension {
            Kind = "WallThickness",
            Direction = wall.Direction,
            Side = left?.Side ?? right?.Side ?? wall.Direction.PerpendicularLeft(),
            Z = wall.Left.Line.Z,
            LinePosition = position,
            ContourPosition = position,
            SourceLoopIndex = wall.Left.Loop.Index,
            WallThicknessSegment = segment,
            Anchors = [.. (left?.Anchors.Take(segment) ?? []), low, high, .. (right?.Anchors.Skip(1) ?? [])],
            Sources = ["Толщина стены " + wall.Id]
        };
        if(left != null) {
            foreach(var pair in left.TextOffsets) {
                dimension.TextOffsets.Add(pair.Key, pair.Value);
            }
        }
        if(right != null) {
            foreach(var pair in right.TextOffsets) {
                dimension.TextOffsets.Add(segment + 1 + pair.Key, pair.Value);
            }
        }
        return dimension;
    }
}

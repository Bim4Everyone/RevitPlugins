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

        private Point2D SectionCenter(double position) {
            var alongWall = Direction.PerpendicularLeft() * position;
            return Direction * ((LeftCoordinate + RightCoordinate) / 2) + alongWall;
        }

        private Point2D LeftSectionPoint(double position) {
            return Direction * LeftCoordinate + Direction.PerpendicularLeft() * position;
        }

        private Point2D RightSectionPoint(double position) {
            return Direction * RightCoordinate + Direction.PerpendicularLeft() * position;
        }

        private bool IsInOpening(double position, bool doorsOnly = false) {
            if(position <= From + Tolerance || position >= To - Tolerance) {
                return false;
            }
            var options = Left.Room.PlanningOptions;
            var center = SectionCenter(position);
            return options.Openings.Any(o => o.WallId == Id && (!doorsOnly || !o.IsWindow)
                                             && o.Contains(center, Tolerance));
        }

        private bool OnFaces(double position) {
            return LeftFace.ContainsOnSection(LeftSectionPoint(position))
                   && RightFace.ContainsOnSection(RightSectionPoint(position));
        }

        public bool Contains(double position) {
            if(position <= From + Tolerance || position >= To - Tolerance) {
                return false;
            }
            if(IsInOpening(position)) {
                return Left.Room.PlanningOptions.AllowDimensionsInOpenings;
            }
            return OnFaces(position);
        }

        public bool IsInDoorOpening(double position) {
            return IsInOpening(position, doorsOnly: true);
        }

        // Линия проходит по телу общей стены, а не по проёму между её плоскостями.
        public bool IsInWallBody(double position) {
            return position > From + Tolerance && position < To - Tolerance
                   && !IsInOpening(position) && OnFaces(position);
        }
    }

    private sealed class SharedRun {
        public SharedRun(int unit, List<SharedWall> sections) {
            Unit = unit;
            Sections = sections;
        }

        public int Unit { get; }
        public List<SharedWall> Sections { get; }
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
        var shapes = rooms.ToDictionary(room => room, room => new ContourDimensionPlanner.RoomShape(room.Contour));
        var represented = new List<SharedWall>();
        var standalone = new List<(SharedWall Wall, VirtualDimension Dimension)>();
        var groups = new List<(ElementId Key, List<List<SharedWall>> Pairs)>();
        var units = new List<List<SharedWall>>();
        var unitOf = new Dictionary<SharedWall, int>();
        foreach(var wall in rooms.SelectMany((room, index) => GetBoundaries(room, index))
                    .GroupBy(b => b.Line.SourceId)
                    .Where(g => g.Select(b => b.RoomIndex).Distinct().Skip(1).Any())) {
            var faces = getWallFaces(wall.Key);
            if(faces.Count < 2) {
                continue;
            }
            var pairs = GetSharedWalls(wall.ToList(), faces).GroupBy(pair => (
                    Math.Min(pair.Left.RoomIndex, pair.Right.RoomIndex),
                    Math.Max(pair.Left.RoomIndex, pair.Right.RoomIndex)))
                .Select(pair => pair.ToList()).ToList();
            foreach(var pair in pairs) {
                int unit = units.Count;
                units.Add(pair);
                foreach(var section in pair) {
                    unitOf[section] = unit;
                }
            }
            groups.Add((wall.Key, pairs));
        }
        // Геометрически непрерывный участок может состоять из нескольких элементов стены.
        // Размер толщины оставляет один представитель участка; при отказе пробуются остальные сечения.
        var runsBySection = new Dictionary<SharedWall, SharedRun>();
        var allSections = units.SelectMany(unit => unit).ToList();
        if(allSections.Count > 0) {
            var parent = Enumerable.Range(0, allSections.Count).ToArray();
            int Find(int index) {
                while(parent[index] != index) {
                    parent[index] = parent[parent[index]];
                    index = parent[index];
                }
                return index;
            }
            for(int i = 0; i < allSections.Count; i++) {
                for(int j = i + 1; j < allSections.Count; j++) {
                    if(!SameContinuousWallRun(allSections[i], allSections[j])) {
                        continue;
                    }
                    int first = Find(i);
                    int second = Find(j);
                    if(first != second) {
                        parent[first] = second;
                    }
                }
            }
            foreach(var component in Enumerable.Range(0, allSections.Count).GroupBy(Find)) {
                var runSections = component.Select(index => allSections[index]).ToList();
                if(runSections.Select(section => section.Id).Distinct().Count() < 2) {
                    continue;
                }
                var ordered = runSections
                    .OrderByDescending(section => section.To - section.From)
                    .ThenBy(section => section.From)
                    .ThenBy(section => section.To)
                    .ThenBy(section => section.Left.RoomIndex)
                    .ThenBy(section => section.Right.RoomIndex)
                    .ThenBy(section => section.LeftCoordinate)
                    .ThenBy(section => section.RightCoordinate)
                    .ThenBy(section => section.Left.Line.Z)
                    .ToList();
                var run = new SharedRun(unitOf[ordered[0]], ordered);
                foreach(var section in ordered) {
                    runsBySection[section] = run;
                }
            }
        }
        var processedRuns = new HashSet<SharedRun>();
        var representedRuns = new HashSet<SharedRun>();
        foreach(var group in groups) {
            var deferred = new List<SharedWall>();
            foreach(var pair in group.Pairs) {
                int unitIndex = unitOf[pair[0]];
                var ownedRuns = new List<SharedRun>();
                foreach(var section in pair) {
                    if(runsBySection.TryGetValue(section, out var run) && run.Unit == unitIndex
                       && !ownedRuns.Contains(run)) {
                        ownedRuns.Add(run);
                    }
                }
                foreach(var run in ownedRuns) {
                    if(!processedRuns.Add(run)) {
                        continue;
                    }
                    int before = deferred.Count;
                    var candidates = run.Sections
                        .Where(section => !represented.Any(existing => SamePlacedRun(section, existing))).ToList();
                    if(candidates.Count == 0) {
                        continue;
                    }
                    var placedRun = candidates.FirstOrDefault(section =>
                        TryPlace(section, rooms, shapes, tryCreate, standalone, deferred));
                    if(placedRun != null) {
                        represented.Add(placedRun);
                        representedRuns.Add(run);
                        foreach(var wallId in run.Sections.Select(section => section.Id).Distinct()) {
                            if(wallId == placedRun.Id) {
                                continue;
                            }
                            var other = run.Sections.First(section => section.Id == wallId);
                            other.Left.Room.PlanningLog.Add(
                                $"Толщина стены {wallId}: непрерывный участок представлен толщиной стены {placedRun.Id}");
                        }
                    } else if(deferred.Count == before) {
                        foreach(var wallId in run.Sections.Select(section => section.Id).Distinct()) {
                            var first = run.Sections.First(section => section.Id == wallId);
                            first.Left.Room.PlanningLog.Add(
                                $"Толщина стены {wallId}: свободное положение не найдено");
                        }
                    }
                }
                var plain = pair.Where(section => !runsBySection.ContainsKey(section)).ToList();
                if(plain.Count == 0) {
                    continue;
                }
                var sections = plain.Where(w => !represented.Any(existing => SamePlacedRun(w, existing)))
                    .OrderByDescending(w => w.To - w.From).ToList();
                if(sections.Count == 0) {
                    continue;
                }
                int beforePlain = deferred.Count;
                var placed = sections.FirstOrDefault(w => TryPlace(w, rooms, shapes, tryCreate, standalone, deferred));
                if(placed != null) {
                    represented.Add(placed);
                } else if(beforePlain == deferred.Count) {
                    sections[0].Left.Room.PlanningLog.Add($"Толщина стены {group.Key}: свободное положение не найдено");
                }
            }
            // Не занимаем стену стандартным текстом, пока в другом сечении возможна выноска.
            // Состав рядов мог измениться, поэтому заново проверяем сечение и соседей.
            // Успешный представитель непрерывной компоненты исключает остальные её сечения из резерва.
            foreach(var section in deferred) {
                runsBySection.TryGetValue(section, out var representedRun);
                if(representedRun != null && representedRuns.Contains(representedRun)) {
                    continue;
                }
                if(represented.Any(r => SamePlacedRun(section, r))) {
                    continue;
                }
                if(TryPlace(section, rooms, shapes, tryCreate, standalone, null)) {
                    represented.Add(section);
                    if(representedRun != null) {
                        representedRuns.Add(representedRun);
                    }
                } else {
                    section.Left.Room.PlanningLog.Add(
                        $"Толщина стены {section.Id}: свободное положение не найдено");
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

    // Новый локальный критерий RT-016 не меняет SameWallRun для частей одного элемента.
    private static bool SamePlacedRun(SharedWall first, SharedWall second) {
        return first.Id == second.Id && SameWallRun(first, second);
    }

    private static bool SameContinuousWallRun(SharedWall first, SharedWall second) {
        double tolerance = Math.Min(first.Tolerance, second.Tolerance);
        return first.Direction.DistanceTo(second.Direction) <= _directionTolerance
               && Math.Abs(first.Left.Line.Z - second.Left.Line.Z) <= tolerance
               && Math.Abs(first.LeftCoordinate - second.LeftCoordinate) <= tolerance
               && Math.Abs(first.RightCoordinate - second.RightCoordinate) <= tolerance
               && Math.Abs((first.RightCoordinate - first.LeftCoordinate)
                           - (second.RightCoordinate - second.LeftCoordinate)) <= tolerance
               && Math.Min(first.Left.RoomIndex, first.Right.RoomIndex)
                  == Math.Min(second.Left.RoomIndex, second.Right.RoomIndex)
               && Math.Max(first.Left.RoomIndex, first.Right.RoomIndex)
                  == Math.Max(second.Left.RoomIndex, second.Right.RoomIndex)
               && Math.Max(first.From, second.From) <= Math.Min(first.To, second.To) + tolerance;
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
        List<(SharedWall Wall, VirtualDimension Dimension)> standalone, List<SharedWall> deferred) {
        var left = wall.Left.Room;
        var right = wall.Right.Room;
        var candidates = new List<(RoomRunResult Room, VirtualDimension Dimension, VirtualDimension Left,
            VirtualDimension Right, TextConflictCounter.ThicknessPlacement Placement, RoomRunResult Side,
            bool OutsideOpening, bool RowCompatible, bool OutsideSearch)>();
        var neighbors = rooms.SelectMany(room => room.Dimensions.Select(d => (Dimension: d, room.PlanningOptions)))
            .ToDictionary(item => item.Dimension, item => item.PlanningOptions);
        var extensions = new Dictionary<VirtualDimension, TextOffset>();
        var leftRows = GetRows(wall.Left, wall.Direction, wall.LeftCoordinate, wall.Tolerance, isLeft: true).ToList();
        var rightRows = GetRows(wall.Right, wall.Direction, wall.RightCoordinate, wall.Tolerance, isLeft: false)
            .ToList();
        var rowCompatibility = new Dictionary<double, bool>();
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
        // При разрешённых проёмах предпочитаем допустимое сечение вне дверного проёма и коробки.
        // Штатные станции могут целиком попасть в проём, поэтому ищем сечения в свободных частях стены.
        var outsideStations = new List<double>();
        if(left.PlanningOptions.AllowDimensionsInOpenings
           && stations.Count > 0 && !candidates.Any(c => c.OutsideOpening)) {
            for(int divisions = 16;
                divisions <= _maxStationDivisions
                && candidates.Count(c => c.OutsideOpening && !c.Placement.Standard) < _nativeAttempts;
                divisions *= 2) {
                for(int i = 1; i < divisions; i += 2) {
                    double position = wall.From + span * i / divisions;
                    if(outsideStations.Any(p => Math.Abs(p - position) <= wall.Tolerance)
                       || !wall.Contains(position) || wall.IsInDoorOpening(position)) {
                        continue;
                    }
                    outsideStations.Add(position);
                    AddCandidates(position, null, null, outsideSearch: true);
                }
            }
        }
        // Проём может занять штатные сечения. Проверяем промежуточные и оставляем варианты на случай отказа Revit.
        if(candidates.All(c => c.Placement.Standard) && stations.Count < positions.Count) {
            for(int divisions = 16;
                divisions <= _maxStationDivisions && candidates.Count(c => !c.Placement.Standard) < _nativeAttempts;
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
        bool extend = candidates.Any(c => !c.Placement.Standard)
                      && candidates.All(c => c.Placement.Standard
                          || c.Left is null && c.Right is null && c.Placement.CrossesArc);
        if(extend) {
            foreach(double position in stations.Concat(outsideStations)) {
                bool outsideSearch = !stations.Any(p => Math.Abs(p - position) <= wall.Tolerance)
                                    && outsideStations.Any(p => Math.Abs(p - position) <= wall.Tolerance);
                AddCandidates(position, null, null, extendSearch: true, outsideSearch: outsideSearch);
            }
        }
        if(deferred != null && candidates.Count > 0 && candidates.All(c => c.Placement.Standard)
           && extensions.Count == 0) {
            deferred.Add(wall);
            return false;
        }
        // Прямое продолжение заменяет отдельную выноску, сохраняя приоритет уже подобранного ряда.
        bool separateWithoutCrossing = candidates.Any(c =>
            c.Left is null && c.Right is null && c.Placement.Offset.Leader && !c.Placement.CrossesLines);
        // Исходное решение C4 на текущей геометрии: дополнительные станции A/B3/B4 в него не входят.
        var c4Ranked = candidates.OrderBy(c => c.Placement.Standard ? 1 : 0)
            // Для стандартного текста сохраняем исходный ряд, не склеивая два независимых ряда.
            .ThenBy(c => c.Placement.Standard && c.Left != null && c.Right != null)
            .ThenBy(c => extend && c.Placement.CrossesArc)
            .ThenBy(c => c.Placement.CrossesLines || !c.Placement.Offset.Leader && !separateWithoutCrossing)
            .ThenBy(c => (c.Left is null ? 1 : 0) + (c.Right is null ? 1 : 0))
            .ThenBy(c => c.Placement.CrossesArc)
            .ThenByDescending(c => c.Placement.Aligned)
            .ThenBy(c => c.Placement.Offset.Leader)
            .ThenBy(c => c.Placement.Residual)
            .ThenBy(c => c.Placement.Cost)
            .ToList();
        var baseCandidates = c4Ranked.Where(c => !c.OutsideSearch).ToList();
        var baseChoice = baseCandidates.FirstOrDefault();
        var ranked = baseCandidates.Concat(c4Ranked.Where(c => c.OutsideSearch)).ToList();
        if(baseCandidates.Count > 0 && !baseChoice.Placement.Standard && !baseChoice.OutsideOpening) {
            // Исходный кандидат внутри проёма: допустимо только внепроёмное улучшение,
            // сохраняющее существующие ряды (или независимое, если рядов на стене нет).
            bool hasExistingRows = leftRows.Concat(rightRows).Any(d =>
                d.LinePosition > wall.From + wall.Tolerance && d.LinePosition < wall.To - wall.Tolerance);
            var improvements = c4Ranked.Where(c => !c.Placement.Standard && c.OutsideOpening
                && (c.RowCompatible || c.Left != null && c.Right != null || !hasExistingRows)).ToList();
            if(improvements.Count > 0) {
                ranked = improvements.Concat(c4Ranked.Where(c => !improvements.Contains(c))).ToList();
            }
        }
        bool hasStandalone = candidates.Any(c => c.Left is null && c.Right is null);
        int attempts = 0;
        int preferredAttempts = 0;
        bool hasLeader = candidates.Any(c => c.Left is null && c.Right is null && c.Placement.Offset.Leader);
        foreach(var candidate in ranked) {
            var (room, dimension, a, b, placement, side, _, _, _) = candidate;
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
                placement = new TextConflictCounter.ThicknessPlacement(direct, false, Math.Abs(direct.Along));
            } else if(!TryOffset(offset)) {
                continue;
            }

            bool TryOffset(TextOffset candidateOffset) {
                extensions.Remove(dimension);
                dimension.TextOffsets[dimension.WallThicknessSegment.Value] = candidateOffset;
                if(TextConflictCounter.TryWithBendCheck(dimension, candidateOffset, shapes[side],
                       room.PlanningOptions, placement.Fallback?.Level == 2, () => tryCreate(room, dimension))) {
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
            if(!usesRow && (offset.Leader || placement.Standard)) {
                standalone.Add((wall, dimension));
            }
            RecordPlacement(room, dimension, placement, side);
            return true;
        }
        return false;

        bool RowCompatible(double position) {
            if(!rowCompatibility.TryGetValue(position, out bool compatible)) {
                compatible = CanAlignRows(wall, position, leftRows, rightRows, shapes);
                rowCompatibility[position] = compatible;
            }
            return compatible;
        }

        void AddCandidates(double position, VirtualDimension a, VirtualDimension b,
            bool extendSearch = false, bool outsideSearch = false) {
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
            bool outsideOpening = !wall.IsInDoorOpening(position);
            bool rowCompatible = RowCompatible(position);
            foreach(var side in new[] { (Room: left, Sign: -1), (Room: right, Sign: 1) }) {
                var owner = a != null ? left : b != null ? right : side.Room;
                var placement = TextConflictCounter.FindWallThicknessTextPlacement(dimension, side.Sign,
                    shapes[side.Room], owner.PlanningOptions, neighbors, side.Room.PlanningOptions,
                    out var straight, extendSearch: extendSearch);
                if(straight != null && (a != null || b != null)) {
                    extensions[dimension] = straight;
                } else if(straight != null) {
                    var direct = new TextConflictCounter.ThicknessPlacement(straight, false, Math.Abs(straight.Along));
                    candidates.Add((owner, dimension, a, b, direct, side.Room, outsideOpening, rowCompatible, outsideSearch));
                }
                if(placement != null) {
                    candidates.Add((owner, dimension, a, b, placement, side.Room, outsideOpening, rowCompatible, outsideSearch));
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

    // Обновляем запись конкретного размера только после принятия изменения. Одна стена может иметь несколько рядов.
    internal static void RecordPlacement(RoomRunResult room, VirtualDimension dimension,
        TextConflictCounter.ThicknessPlacement placement, RoomRunResult side) {
        var offset = placement.Offset;
        string source = dimension.Sources[0];
        string kind = dimension.Anchors.Count > 2 ? "общая цепочка" : "отдельный размер";
        string note = placement.Aligned ? ", текст выровнен с проёмом" : "";
        if(offset.Leader) {
            // Для просвета исключаем только части измеряемой стены, не всю объединённую линию.
            var shape = new ContourDimensionPlanner.RoomShape(side.Contour, splitMerged: true);
            TextConflictCounter.MeasureAcceptedLeader(dimension, placement, shape, room.PlanningOptions,
                side.PlanningOptions);
            if(placement.CrossesArc) {
                note += ", полка пересекает дугу двери";
            }
            if(placement.CrossesWalls) {
                note += placement.ReentersWall
                    ? ", диагональ повторно заходит в измеряемую стену" : ", диагональ пересекает стену";
            }
            if(placement.ShelfObstacle) {
                note += ", полка пересекает сантехнику или полотно двери";
            }
        }
        var log = room.PlanningLog;
        int index = dimension.AcceptedThicknessPlacement?.LogIndex ?? log.Count;
        placement.LogIndex = index;
        dimension.AcceptedThicknessPlacement = placement;
        string shifts = $"вдоль {Mm(offset.Along)} мм, поперёк {Mm(offset.Across)} мм";
        Write($"{source}: {kind}, {offset.Mode}{note}, {shifts}");
        if(placement.Standard) {
            string failure = placement.Fallback is { Level: 0 } failed
                ? $", оба уровня без результата, проверено {failed.CheckedLevel1}/{failed.CheckedLevel2}" : "";
            Write($"{source}: стандартное положение текста без выноски ({placement.StandardReason}{failure})");
        } else if(offset.Leader) {
            string search = placement.Fallback is { } fallback
                ? $"резервный поиск уровня {fallback.Level} ({fallback.Reason}); "
                  + $"кандидатов {fallback.Candidates}, проверено {fallback.CheckedLevel1}/{fallback.CheckedLevel2}, "
                  + $"отклонено 1: {fallback.RejectedLevel1}; отклонено 2: {fallback.RejectedLevel2}; "
                : "";
            string Gap(double value) => value == double.MaxValue ? "нет соседних стен" : Mm(value) + " мм";
            string origin = dimension.ActualWallThicknessLeaderEnd.HasValue ? "изгиб Revit" : "расчётный изгиб";
            string valid = placement.ShelfValid ? "допустимо" : "недопустимо";
            Write($"{source}: {search}{origin}, диагональ {Mm(placement.Diagonal)} мм, "
                + $"просвет {Gap(placement.Clearance)}, просвет полки {Gap(placement.ShelfClearance)}, "
                + $"{shifts}, после AdjustShelf {valid}");
        }

        void Write(string line) {
            if(index == log.Count) {
                log.Add(line);
            } else {
                log[index] = line;
            }
            index++;
        }
    }

    // Проверка допустимости сдвига существующего ряда к сечению толщины. Только чтение состояния.
    private static bool CanMoveRow(SharedWall wall, VirtualDimension row, RoomRunResult room, double position,
        ContourDimensionPlanner.RoomShape shape) {
        var options = room.PlanningOptions;
        double shift = Math.Abs(position - row.LinePosition);
        double minimumOffset = options.Offset - shift;
        return row.Kind == "Contour" && row.Anchors.Count == 2 && row.Status is null && row.TextOffsets.Count == 0
               && shift > wall.Tolerance && shift <= options.TextSize * _alignmentShiftRatio
               && minimumOffset > options.CoordinateTolerance
               && row.Anchors.All(a => a.WitnessLength(position) <= options.MaxWitnessLine)
               && !ContourDimensionPlanner.MovesTextAcrossIgnoredWall(row, position, options)
               && ContourDimensionPlanner.IsLocalChainPositionValid(shape, row, position,
                   room.Dimensions, options, minimumOffset: minimumOffset);
    }

    // Есть ли существующая пара рядов, которую действующие правила позволяют совместить с указанным сечением.
    private static bool CanAlignRows(SharedWall wall, double position,
        IReadOnlyList<VirtualDimension> leftRows, IReadOnlyList<VirtualDimension> rightRows,
        IReadOnlyDictionary<RoomRunResult, ContourDimensionPlanner.RoomShape> shapes) {
        double tolerance = wall.Tolerance;
        foreach(var leftRow in leftRows.Where(d => d.LinePosition > wall.From + tolerance
                                                   && d.LinePosition < wall.To - tolerance
                                                   && !wall.IsInWallBody(d.LinePosition))) {
            if(!CanMoveRow(wall, leftRow, wall.Left.Room, position, shapes[wall.Left.Room])) {
                continue;
            }
            if(rightRows.Any(d => Math.Abs(d.LinePosition - leftRow.LinePosition) <= tolerance
                                  && CanMoveRow(wall, d, wall.Right.Room, position, shapes[wall.Right.Room]))) {
                return true;
            }
        }
        return false;
    }

    private static void TryAlignRows(SharedWall wall, VirtualDimension thickness,
        IReadOnlyDictionary<RoomRunResult, ContourDimensionPlanner.RoomShape> shapes,
        IReadOnlyDictionary<VirtualDimension, PlanningOptions> neighbors,
        Func<VirtualDimension, Point2D, bool> tryMoveLeader) {
        double position = thickness.LinePosition;
        var left = GetRows(wall.Left, wall.Direction, wall.LeftCoordinate, wall.Tolerance, isLeft: true)
            .FirstOrDefault(d => d.LinePosition > wall.From + wall.Tolerance
                                 && d.LinePosition < wall.To - wall.Tolerance
                                 && CanMove(d, wall.Left.Room) && !wall.IsInWallBody(d.LinePosition));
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
                    shapes[side.Room], neighbors[thickness], neighbors, obstacles, out _);
                if(placement is null || placement.Residual || placement.Standard
                   || !TextConflictCounter.IsThicknessLeaderClear(
                        thickness, placement.Offset, shapes[side.Room], side.Sign, neighbors, obstacles)) {
                    continue;
                }
                thickness.TextOffsets[0] = placement.Offset;
                bool valid = GetProblems(leftRoom).IsSubsetOf(leftProblems)
                             && GetProblems(rightRoom).IsSubsetOf(rightProblems)
                             && new[] { left, right }.All(d => TextConflictCounter.FindConflict(
                                 d, position, neighbors.Keys, neighbors[d], other => neighbors[other]) is null);
                // Revit должен видеть исходный режим до подтверждения перехода на выноску.
                thickness.TextOffsets[0] = original;
                if(!valid) {
                    continue;
                }
                var delta = thickness.Direction * (placement.Offset.Along - original.Along)
                            + thickness.Perpendicular * (placement.Offset.Across - original.Across);
                if(TextConflictCounter.TryWithBendCheck(thickness, placement.Offset, shapes[side.Room],
                       neighbors[thickness], placement.Fallback?.Level == 2, () => tryMoveLeader(thickness, delta))) {
                    thickness.TextOffsets[0] = placement.Offset;
                    aligned = true;
                    var owner = leftRoom.Dimensions.Contains(thickness) ? leftRoom : rightRoom;
                    RecordPlacement(owner, thickness, placement, side.Room);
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
            return CanMoveRow(wall, row, room, position, shapes[room]);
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

    private static string Mm(double value) {
        return Math.Round(value * 304.8, 1).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
    }
}

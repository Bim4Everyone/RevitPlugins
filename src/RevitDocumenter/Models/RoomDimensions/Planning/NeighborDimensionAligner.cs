using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitDocumenter.Models.RoomDimensions.Contours;
using RevitDocumenter.Models.RoomDimensions.Layout;

namespace RevitDocumenter.Models.RoomDimensions.Planning;

/// <summary>
/// Выравнивает соседние размерные линии через общую границу помещений перед созданием размеров.
/// </summary>
internal static class NeighborDimensionAligner {
    private sealed class Candidate {
        public Candidate(RoomRunResult room, ContourDimensionPlanner.RoomShape shape, VirtualDimension dimension) {
            Room = room;
            Shape = shape;
            Dimension = dimension;
            StartBoundary = GetBoundarySource(room.Contour, dimension.Anchors[0]);
            EndBoundary = GetBoundarySource(room.Contour, dimension.Anchors[dimension.Anchors.Count - 1]);
        }

        public RoomRunResult Room { get; }
        public ContourDimensionPlanner.RoomShape Shape { get; }
        public VirtualDimension Dimension { get; }
        public ElementId StartBoundary { get; }
        public ElementId EndBoundary { get; }
    }

    private sealed class Layout {
        public Layout(Candidate candidate, List<string> log = null) {
            Candidate = candidate;
            Position = candidate.Dimension.LinePosition;
            Offsets = new Dictionary<int, TextOffset>(candidate.Dimension.TextOffsets);
            Log = log;
        }

        public Candidate Candidate { get; }
        public double Position { get; }
        public Dictionary<int, TextOffset> Offsets { get; }
        public List<string> Log { get; }

        public void Restore() {
            var dimension = Candidate.Dimension;
            dimension.LinePosition = Position;
            dimension.TextOffsets.Clear();
            foreach(var offset in Offsets) {
                dimension.TextOffsets.Add(offset.Key, offset.Value);
            }
        }
    }

    private const int _maxGroupSize = 4;
    private const int _clearanceSteps = 16;
    private const int _wallThicknessClearanceSteps = 8;
    private const double _directionTolerance = 1e-9;
    private const double _distanceTolerance = 1e-7;
    private static readonly double _maxGap = UnitUtilsHelper.ConvertToInternalValue(500);

    public static void Align(IEnumerable<RoomRunResult> rooms) {
        var planned = rooms.Where(r => r.PlanningOptions != null).ToList();
        Align(planned, afterOpenings: false, alignOpenings: false);
    }

    public static void AlignWithOpenings(IEnumerable<RoomRunResult> rooms) {
        var planned = rooms.Where(r => r.PlanningOptions != null).ToList();
        if(!planned.Any(r => r.Dimensions.Any(d => d.Kind == "Openings"))) {
            return;
        }

        // Сначала выравниваем общие размеры: это может освободить место для переноса первого яруса.
        Align(planned, afterOpenings: true, alignOpenings: false);
        Align(planned, afterOpenings: true, alignOpenings: true);
    }

    public static void RefineIsolatedChains(IEnumerable<RoomRunResult> rooms, int skipMaxSegments = 0) {
        var planned = rooms.Where(r => r.PlanningOptions != null).ToList();
        var candidates = planned.SelectMany(r => GetCandidates(r, alignOpenings: false, requireBoundary: false)).ToList();
        var viewOptions = planned.SelectMany(r => r.Dimensions.Select(d => (Dimension: d, r.PlanningOptions)))
            .ToDictionary(x => x.Dimension, x => x.PlanningOptions);
        foreach(var candidate in candidates.Where(c => c.Dimension.Kind == "Chain" || c.Room.Dimensions.Any(d =>
                    d.OpeningWallTotal == c.Dimension && d.Anchors.Count - 1 > skipMaxSegments))) {
            var options = candidate.Room.PlanningOptions;
            var issues = GetClearanceIssues(candidate);
            if((issues.Openings == 0 && (candidate.Dimension.Kind != "Chain" || issues.Axis == 0))
               || options.TextSize <= options.CoordinateTolerance
               || candidates.Any(neighbor => IsAlignedNeighbor(candidate, neighbor))) {
                continue;
            }
            MoveIsolatedChain(candidate, viewOptions, issues);
            if(candidate.Dimension.Kind == "Contour" && GetClearanceIssues(candidate).Openings > 0) {
                MoveFirstTier(candidate, planned, viewOptions);
            }
        }
    }

    public static void RefineRowsNearWallThicknesses(IEnumerable<RoomRunResult> rooms) {
        var planned = rooms.ToList();
        var viewOptions = planned.SelectMany(r => r.Dimensions.Select(d => (Dimension: d, r.PlanningOptions)))
            .ToDictionary(x => x.Dimension, x => x.PlanningOptions);
        var middleThicknesses = viewOptions.Keys.Where(d => d.WallThicknessSegment is int segment
            && segment > 0 && segment < d.Anchors.Count - 2).ToList();
        foreach(var candidate in planned.SelectMany(r => GetCandidates(r, alignOpenings: false, requireBoundary: false))
                    .Where(c => c.Dimension.Kind == "Contour" && c.Dimension.Anchors.Count == 2)) {
            if(middleThicknesses.Any(d => IsBesideThickness(candidate, d))) {
                MoveAwayFromThickness(candidate, viewOptions);
            }
        }
    }

    private static bool IsBesideThickness(Candidate candidate, VirtualDimension thickness) {
        var row = candidate.Dimension;
        var options = candidate.Room.PlanningOptions;
        double alignment = row.Perpendicular.Dot(thickness.Direction);
        if(Math.Abs(alignment) < 1 - _directionTolerance) {
            return false;
        }
        int segment = thickness.WallThicknessSegment.Value;
        int sign = Math.Sign(thickness.TextOffsets[segment].Along);
        double face = thickness.Anchors[segment + (sign > 0 ? 1 : 0)].Coordinate;
        double gap = sign * (row.LinePosition * alignment - face);
        double tick = thickness.LinePosition * row.Direction.Dot(thickness.Perpendicular);
        return row.SideSign == sign * Math.Sign(alignment) && gap >= 0
               && gap <= options.PreferredOverallTierStep + options.TextSize
               && tick > row.Min && tick < row.Max;
    }

    private static void MoveAwayFromThickness(Candidate candidate,
        Dictionary<VirtualDimension, PlanningOptions> viewOptions) {
        var room = candidate.Room;
        var options = room.PlanningOptions;
        var row = candidate.Dimension;
        double original = row.LinePosition;
        var equipment = GetEquipmentConflicts(candidate);
        int gridConflicts = CountGridConflicts(candidate);
        var problems = GetProblems(candidate);
        for(int i = _wallThicknessClearanceSteps; i > 0; i--) {
            double shift = row.SideSign * i * options.TierStep / 2;
            double target = original + shift;
            if(Math.Abs(shift) < options.TextSize || !IsValidPosition(candidate, target)
               || ContourDimensionPlanner.MovesTextAcrossIgnoredWall(row, target, options)) {
                continue;
            }
            row.LinePosition = target;
            if(CountGridConflicts(candidate) <= gridConflicts && GetProblems(candidate).IsSubsetOf(problems)
               && !GetEquipmentConflicts(candidate).Except(equipment).Any()
               && TextConflictCounter.FindConflict(row, target, viewOptions.Keys, options, d => viewOptions[d]) == null) {
                double mm = UnitUtilsHelper.ConvertFromInternalValue(shift);
                room.PlanningLog.Add($"Просвет рядом с толщиной [{string.Join(", ", row.Sources)}]: {mm:0.#} мм");
                return;
            }
            row.LinePosition = original;
        }
    }

    // Если общий размер зажат поперечными подписями, пробуем освободить просвет со стороны проёмов.
    private static void MoveFirstTier(Candidate total, List<RoomRunResult> rooms,
        Dictionary<VirtualDimension, PlanningOptions> viewOptions) {
        var room = total.Room;
        var options = room.PlanningOptions;
        var chain = room.Dimensions.FirstOrDefault(d => d.OpeningWallTotal == total.Dimension);
        if(chain is null || chain.Status != null) {
            return;
        }
        var tier = new Candidate(room, total.Shape, chain);
        if(rooms.SelectMany(r => GetCandidates(r, alignOpenings: true)).Any(c => IsAlignedNeighbor(tier, c))) {
            return;
        }
        var initial = new Layout(tier);
        var problems = GetProblems(tier);
        var equipment = GetEquipmentConflicts(tier);
        int grids = GetClearanceIssues(tier).Axis;
        for(int i = 1; i <= 4; i++) {
            double shift = -chain.SideSign * i * options.TextSize / 8;
            double target = initial.Position + shift;
            if((target - chain.ContourPosition) * chain.SideSign < options.Offset - options.CoordinateTolerance
               || !IsValidPosition(tier, target)
               || ContourDimensionPlanner.MovesTextAcrossIgnoredWall(chain, target, options)) {
                continue;
            }
            chain.LinePosition = target;
            // Полки со стороны стены оставляем на прежнем месте, если диагональ можно укоротить.
            foreach(var pair in initial.Offsets.Where(p => p.Value.Leader && p.Value.Across * shift > 0)) {
                var offset = pair.Value;
                if(Math.Abs(offset.Across) > Math.Abs(shift) + options.TextSize / 2) {
                    chain.TextOffsets[pair.Key] = new TextOffset(
                        offset.Along, offset.Across - shift, offset.Mode, true);
                }
            }
            if(GetClearanceIssues(total).Openings == 0 && GetClearanceIssues(tier).Axis <= grids
               && GetProblems(tier).IsSubsetOf(problems) && !GetEquipmentConflicts(tier).Except(equipment).Any()
               && !HasViewConflict(tier, viewOptions)) {
                double mm = UnitUtilsHelper.ConvertFromInternalValue(shift);
                room.PlanningLog.Add($"Просвет яруса проёмов [{string.Join(", ", chain.Sources)}]: {mm:0.#} мм");
                return;
            }
            initial.Restore();
        }
    }

    private static void MoveIsolatedChain(
        Candidate candidate, Dictionary<VirtualDimension, PlanningOptions> viewOptions, (int Axis, int Openings) issues) {
        var dimension = candidate.Dimension;
        var options = candidate.Room.PlanningOptions;
        var initial = new Layout(candidate);
        double original = initial.Position;
        double step = options.TextSize / 8;
        // При обходе оси сначала пробуем сторону текста. От яруса проёмов уходим внутрь помещения.
        int preferredSign = issues.Axis > 0
            ? Math.Sign(DimensionTextHelper.GetTextSide(dimension.Direction).Dot(dimension.Perpendicular))
            : dimension.SideSign;
        var problems = GetProblems(candidate);
        var equipment = GetEquipmentConflicts(candidate);
        foreach(int sign in new[] { preferredSign, -preferredSign }) {
            for(int i = 1; i <= _clearanceSteps; i++) {
                double target = original + sign * i * step;
                if(!IsValidPosition(candidate, target)
                   || ContourDimensionPlanner.MovesTextAcrossIgnoredWall(dimension, target, options)) {
                    continue;
                }
                dimension.LinePosition = target;
                bool accepted = false;
                Layout neighbor = null;
                try {
                    bool returned = issues.Openings > 0
                        && TextConflictCounter.ReturnTextToSegment(dimension, candidate.Room, candidate.Shape);
                    var remaining = GetClearanceIssues(candidate);
                    if(remaining.Axis > issues.Axis || remaining.Openings > issues.Openings || remaining == issues
                       || GetEquipmentConflicts(candidate).Except(equipment).Any()
                       || HasViewConflict(candidate, viewOptions)) {
                        continue;
                    }
                    var added = GetProblems(candidate).Except(problems).ToList();
                    if(added.Count > 0) {
                        if(!returned || added.Count != 1) {
                            continue;
                        }
                        neighbor = MoveAdjacentLeader(candidate, added[0]);
                        if(neighbor is null || HasViewConflict(neighbor.Candidate, viewOptions)
                           || !GetProblems(candidate).IsSubsetOf(problems)) {
                            continue;
                        }
                    }
                    accepted = true;
                    double shift = UnitUtilsHelper.ConvertFromInternalValue(target - original);
                    candidate.Room.PlanningLog.Add(
                        $"Просвет цепочки [{string.Join(", ", dimension.Sources)}]: перенос на {shift:0.#} мм");
                    LogChanges(initial);
                    if(neighbor != null) {
                        LogChanges(neighbor);
                    }
                    return;
                } finally {
                    if(!accepted) {
                        neighbor?.Restore();
                        initial.Restore();
                    }
                }
            }
        }
    }

    // При возврате текста на линию допускаем сдвиг одной соседней полки.
    // Снимок нужен для отката обоих размеров, если раскладка не пройдёт проверку всего вида.
    private static Layout MoveAdjacentLeader(Candidate candidate, (VirtualDimension Dimension, int Segment) issue) {
        var (other, segment) = issue;
        if(other.Kind != "Chain" || other == candidate.Dimension
           || !other.TextOffsets.TryGetValue(segment, out var offset) || !offset.Leader) {
            return null;
        }
        var moved = TextConflictCounter.MoveLeaderAlong(other, segment, candidate.Room, candidate.Shape);
        if(moved is null) {
            return null;
        }
        var initial = new Layout(new Candidate(candidate.Room, candidate.Shape, other));
        other.TextOffsets[segment] = moved;
        return initial;
    }

    private static void LogChanges(Layout initial) {
        var dimension = initial.Candidate.Dimension;
        foreach(var item in initial.Offsets) {
            var offset = dimension.TextOffsets[item.Key];
            if(offset != item.Value) {
                double along = UnitUtilsHelper.ConvertFromInternalValue(offset.Along);
                initial.Candidate.Room.PlanningLog.Add(
                    $"Просвет [{string.Join(", ", dimension.Sources)}], сегмент {item.Key + 1}: "
                    + $"{offset.Mode}, вдоль {along:0.#} мм");
            }
        }
    }

    private static bool IsAlignedNeighbor(Candidate candidate, Candidate neighbor) {
        if(Math.Abs(candidate.Dimension.LinePosition - neighbor.Dimension.LinePosition)
           > candidate.Room.PlanningOptions.CoordinateTolerance) {
            return false;
        }
        return (candidate.EndBoundary is ElementId end && end == neighbor.StartBoundary && CanFollow([candidate], neighbor))
               || (candidate.StartBoundary is ElementId start && start == neighbor.EndBoundary && CanFollow([neighbor], candidate));
    }

    private static (int Axis, int Openings) GetClearanceIssues(Candidate candidate) {
        var room = candidate.Room;
        return (TextConflictCounter.CountGridConflicts(candidate.Dimension, room.PlanningOptions, withGap: true),
            TextConflictCounter.CountOpeningLineConflicts(candidate.Dimension, room.Dimensions, room.PlanningOptions));
    }

    private static void Align(IReadOnlyList<RoomRunResult> planned, bool afterOpenings, bool alignOpenings) {
        var candidates = planned.SelectMany(r => GetCandidates(r, alignOpenings)).OrderBy(c => c.Dimension.Min).ToList();
        var byStart = candidates.Where(c => c.StartBoundary != null).ToLookup(c => c.StartBoundary);
        var used = new HashSet<Candidate>();
        var viewOptions = planned.SelectMany(r => r.Dimensions.Select(d => (Dimension: d, r.PlanningOptions)))
            .ToDictionary(x => x.Dimension, x => x.PlanningOptions);
        foreach(var first in candidates.Where(c => !used.Contains(c))) {
            var group = new List<Candidate> { first };
            while(group.Count < _maxGroupSize && group[group.Count - 1].EndBoundary is ElementId boundary) {
                var next = byStart[boundary].Where(c => !used.Contains(c) && CanFollow(group, c))
                    .OrderBy(c => Math.Abs(c.Dimension.LinePosition - group[group.Count - 1].Dimension.LinePosition))
                    .ThenBy(c => c.Dimension.Min)
                    .FirstOrDefault();
                if(next is null) {
                    break;
                }
                group.Add(next);
            }

            while(group.Count > 1) {
                if((!afterOpenings || alignOpenings || group.Any(HasOpeningTier))
                   && TryAlign(group, viewOptions, afterOpenings)) {
                    used.UnionWith(group);
                    break;
                }
                group.RemoveAt(group.Count - 1);
            }
        }
    }

    private static IEnumerable<Candidate> GetCandidates(RoomRunResult room, bool alignOpenings, bool requireBoundary = true) {
        var shape = new ContourDimensionPlanner.RoomShape(room.Contour);
        return room.Dimensions.Where(d => !d.InvolvesInner && (alignOpenings
                ? d.Kind == "Openings"
                : d.Kind == "Contour" || d.Kind == "Chain"))
            .Select(d => new Candidate(room, shape, d))
            .Where(c => !requireBoundary || c.StartBoundary != null || c.EndBoundary != null);
    }

    private static bool HasOpeningTier(Candidate candidate) {
        var dimension = candidate.Dimension;
        return candidate.Room.Dimensions.Any(d => d.Kind == "Openings"
                                                  && d.SideSign == dimension.SideSign
                                                  && d.Direction.DistanceTo(dimension.Direction) <= _directionTolerance
                                                  && dimension.Sources.Contains(d.Sources[0]));
    }

    private static ElementId GetBoundarySource(RoomContour contour, DimensionAnchor anchor) {
        var element = contour.Outer?.Elements.FirstOrDefault(e => e.Index == anchor.ElementIndex);
        if(contour.Outer?.Index != anchor.LoopIndex || element is not ContourLine line
           || line.SourceId == ElementId.InvalidElementId
           || (line.LinkSourceId != null && line.LinkSourceId != ElementId.InvalidElementId)) {
            return null;
        }
        return line.SourceId;
    }

    private static bool CanFollow(List<Candidate> group, Candidate next) {
        var last = group[group.Count - 1];
        var a = last.Dimension;
        var b = next.Dimension;
        double tolerance = next.Room.PlanningOptions.CoordinateTolerance;
        double gap = b.Min - a.Max;
        return gap >= -_distanceTolerance && gap <= _maxGap + _distanceTolerance && a.SideSign == b.SideSign
               && a.Direction.DistanceTo(b.Direction) <= _directionTolerance
               && group.All(c => c.Room != next.Room
                                 && Math.Abs(c.Dimension.Z - b.Z) <= tolerance
                                 && Math.Abs(c.Dimension.LinePosition - b.LinePosition) <= _maxGap + _distanceTolerance);
    }

    private static bool TryAlign(
        List<Candidate> group, Dictionary<VirtualDimension, PlanningOptions> viewOptions, bool protectEquipment) {
        var original = group.Select(c => new Layout(c)).ToList();
        double min = original.Min(s => s.Position);
        double max = original.Max(s => s.Position);
        double tolerance = group.Min(c => c.Room.PlanningOptions.CoordinateTolerance);
        bool avoidGrid = protectEquipment && group.Any(c => CountGridConflicts(c) > 0);
        if(max - min <= tolerance && !avoidGrid) {
            return false;
        }

        var positions = original.Select(s => s.Position).Distinct().OrderBy(p => p).ToList();
        var midpoints = positions.Zip(positions.Skip(1), (a, b) => (a + b) / 2).ToList();
        double step = group.Min(c => c.Room.PlanningOptions.TextSize) / 4;
        positions.AddRange(midpoints);
        if(step > tolerance) {
            positions.AddRange([min - step, max + step, min - 2 * step, max + 2 * step]);
            if(avoidGrid) {
                positions.AddRange([min - 3 * step, max + 3 * step, min - 4 * step, max + 4 * step]);
            }
        }

        var initialProblems = group.ToDictionary(c => c, GetProblems);
        var initialEquipment = protectEquipment ? group.ToDictionary(c => c, GetEquipmentConflicts) : null;
        List<Layout> best = null;
        (int GridConflicts, int TextChanges, int Moved, double Distance) bestScore =
            (int.MaxValue, int.MaxValue, int.MaxValue, double.MaxValue);
        foreach(double position in positions.Where(p => max - p <= _maxGap + _distanceTolerance
                                                        && p - min <= _maxGap + _distanceTolerance)) {
            var moved = original.Where(s => Math.Abs(s.Position - position) > _distanceTolerance).ToList();
            if(moved.Any(s => !IsValidPosition(s.Candidate, position))) {
                continue;
            }
            try {
                var trial = moved.Select(s => Place(s.Candidate, position)).ToList();
                if(moved.Any(s => !GetProblems(s.Candidate).IsSubsetOf(initialProblems[s.Candidate])
                                  || (initialEquipment != null && GetEquipmentConflicts(s.Candidate)
                                      .Except(initialEquipment[s.Candidate]).Any())
                                  || HasViewConflict(s.Candidate, viewOptions))) {
                    continue;
                }
                int gridConflicts = protectEquipment ? group.Sum(CountGridConflicts) : 0;
                var score = (gridConflicts,
                    trial.Zip(moved, (now, before) => CountTextChanges(before, now, tolerance)).Sum(),
                    moved.Count, moved.Sum(s => Math.Abs(s.Position - position)));
                if(score.CompareTo(bestScore) < 0) {
                    bestScore = score;
                    best = trial;
                }
            } finally {
                foreach(var layout in moved) {
                    layout.Restore();
                }
            }
        }
        if(best is null || best.Count == 0) {
            return false;
        }

        foreach(var layout in best) {
            var candidate = layout.Candidate;
            double shift = UnitUtilsHelper.ConvertFromInternalValue(layout.Position - candidate.Dimension.LinePosition);
            layout.Restore();
            candidate.Room.PlanningLog.Add(
                $"Выравнивание соседних размеров [{string.Join(", ", candidate.Dimension.Sources)}]: "
                + $"сдвиг {shift:0.#} мм, линий в группе {group.Count}");
            candidate.Room.PlanningLog.AddRange(layout.Log);
        }
        return true;
    }

    private static bool IsValidPosition(Candidate candidate, double position) {
        var room = candidate.Room;
        return candidate.Dimension.Anchors.All(a => a.WitnessLength(position)
                                                    <= room.PlanningOptions.MaxWitnessLine
                                                    + room.PlanningOptions.CoordinateTolerance)
               && ContourDimensionPlanner.IsLocalChainPositionValid(
                   candidate.Shape, candidate.Dimension, position, room.Dimensions, room.PlanningOptions);
    }

    private static Layout Place(Candidate candidate, double position) {
        var log = new List<string>();
        candidate.Dimension.LinePosition = position;
        if(candidate.Dimension.Kind == "Openings") {
            candidate.Dimension.TextOffsets.Clear();
        }
        TextConflictCounter.Place(candidate.Room.Dimensions, candidate.Shape.ContainsShape, candidate.Shape.Segments,
            candidate.Room.PlanningOptions, log, new HashSet<VirtualDimension> { candidate.Dimension });
        return new Layout(candidate, log);
    }

    private static HashSet<(VirtualDimension Dimension, int Segment)> GetProblems(Candidate candidate) {
        return TextConflictCounter.GetLayoutProblems(
            candidate.Room.Dimensions, candidate.Shape.ContainsShape, candidate.Room.PlanningOptions);
    }

    private static Dictionary<int, ElementId> GetEquipmentConflicts(Candidate candidate) {
        return TextConflictCounter.GetEquipmentConflicts(candidate.Dimension, candidate.Room.PlanningOptions);
    }

    private static int CountGridConflicts(Candidate candidate) {
        return TextConflictCounter.CountGridConflicts(candidate.Dimension, candidate.Room.PlanningOptions);
    }

    private static bool HasViewConflict(Candidate candidate, Dictionary<VirtualDimension, PlanningOptions> viewOptions) {
        var others = viewOptions.Keys.Except(candidate.Room.Dimensions);
        return TextConflictCounter.FindConflict(candidate.Dimension, candidate.Dimension.LinePosition, others,
            candidate.Room.PlanningOptions, d => viewOptions[d]) != null;
    }

    private static int CountTextChanges(Layout before, Layout after, double tolerance) {
        return before.Offsets.Keys.Union(after.Offsets.Keys).Count(key =>
            !before.Offsets.TryGetValue(key, out var a) || !after.Offsets.TryGetValue(key, out var b)
            || a.Leader != b.Leader || Math.Abs(a.Along - b.Along) > tolerance
            || Math.Abs(a.Across - b.Across) > tolerance);
    }
}

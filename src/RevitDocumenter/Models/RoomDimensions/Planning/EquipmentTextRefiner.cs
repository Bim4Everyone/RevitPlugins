using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitDocumenter.Models.RoomDimensions.Layout;

namespace RevitDocumenter.Models.RoomDimensions.Planning;

/// <summary>
/// Локально освобождает подписи от габаритов оборудования после основной раскладки.
/// </summary>
internal sealed class EquipmentTextRefiner {
    // В каждом направлении проверяем до шести высот текста, с более мелким шагом вдоль линии.
    private const int _lineSteps = 12;
    private const int _textSteps = 24;
    private const int _wallClearanceSteps = 4;

    private readonly RoomRunResult _room;
    private readonly ContourDimensionPlanner.RoomShape _shape;
    private readonly PlanningOptions _options;
    private readonly IReadOnlyDictionary<VirtualDimension, PlanningOptions> _otherDimensions;

    private EquipmentTextRefiner(
        RoomRunResult room, IReadOnlyDictionary<VirtualDimension, PlanningOptions> otherDimensions) {
        _room = room;
        _shape = new ContourDimensionPlanner.RoomShape(room.Contour);
        _options = room.PlanningOptions;
        _otherDimensions = otherDimensions;
    }

    public static void Refine(IEnumerable<RoomRunResult> rooms) {
        var planned = rooms.Where(r => r.PlanningOptions is not null).ToList();
        foreach(var room in planned.Where(r => r.PlanningOptions.EquipmentBounds.Count > 0
                                               && r.PlanningOptions.TextSize > r.PlanningOptions.CoordinateTolerance)) {
            var otherDimensions = planned.Where(r => r != room)
                .SelectMany(r => r.Dimensions.Select(d => (Dimension: d, Options: r.PlanningOptions)))
                .ToDictionary(p => p.Dimension, p => p.Options);
            var refiner = new EquipmentTextRefiner(room, otherDimensions);
            foreach(var dimension in room.Dimensions) {
                refiner.Refine(dimension);
            }
        }
    }

    private void Refine(VirtualDimension dimension) {
        var hits = TextConflictCounter.GetEquipmentConflicts(dimension, _options);
        if(hits.Count == 0) {
            return;
        }

        var problems = GetLayoutProblems();
        bool isChain = dimension.Anchors.Count > 2;
        if(isChain) {
            ShiftLabels(dimension, hits, problems);
        }
        var move = FindLinePosition(dimension, hits, problems);
        if(!isChain && (move is null || move.Value.WindowTick) && ShiftLabels(dimension, hits, problems)) {
            move = FindLinePosition(dimension, hits, problems);
        }
        if(move is { } placement) {
            double shift = placement.Position - dimension.LinePosition;
            dimension.LinePosition = placement.Position;
            _room.PlanningLog.Add($"Оборудование {Name(dimension)}: перенос размерной линии на {Mm(shift)} мм"
                                  + (placement.AdjustedSegments != null ? ", учтён просвет до стены" : "")
                                  + (placement.WindowTick ? ", свободный текст со штрихом на окне" : ""));
        }
        foreach(var hit in TextConflictCounter.GetEquipmentConflicts(dimension, _options, move?.AdjustedSegments)) {
            _room.PlanningLog.Add($"Текст {Name(dimension)} сегмент {Mm(dimension.ExpectedSegments[hit.Key])}: "
                                  + $"оборудование {hit.Value}, подходящий сдвиг не найден");
        }
    }

    private (double Position, bool WindowTick, HashSet<int> AdjustedSegments)? FindLinePosition(
        VirtualDimension dimension,
        Dictionary<int, ElementId> hits,
        HashSet<(VirtualDimension Dimension, int Segment)> problems) {
        if(hits.Count == 0) {
            return null;
        }
        double original = dimension.LinePosition;
        var wallHits = TextConflictCounter.GetWallTextConflicts(dimension, _shape.Segments, _options);
        double step = _options.TextSize / 2;
        var standard = FindBestPosition(Shifts(step, _lineSteps).ToList());
        if(standard is not { } placement) {
            return null;
        }

        // Если перенос от оборудования прижал цифры к стене, проверяем тот же зазор по отпечатку текста.
        var affected = new HashSet<int>(hits.Keys.Where(segment =>
            !dimension.TextOffsets.TryGetValue(segment, out var offset)
            || Math.Abs(offset.Across) <= _options.CoordinateTolerance));
        dimension.LinePosition = placement.Position;
        try {
            affected.IntersectWith(TextConflictCounter.GetWallTextConflicts(dimension, _shape.Segments, _options, affected));
        } finally {
            dimension.LinePosition = original;
        }
        if(affected.Count == 0) {
            return (placement.Position, placement.WindowTick, null);
        }
        var nearby = Shifts(step / 4, _wallClearanceSteps)
            .Select(shift => placement.Position - original + shift).ToList();
        var refined = FindBestPosition(nearby, affected);
        if(refined is { } alternative && alternative.Hits <= placement.Hits
           && (!alternative.WindowTick || placement.WindowTick)) {
            return (alternative.Position, alternative.WindowTick, affected);
        }
        return (placement.Position, placement.WindowTick, null);

        (double Position, bool WindowTick, int Hits)? FindBestPosition(List<double> shifts, HashSet<int> adjustInk = null) {
            int coarseCount = shifts.Count;
            (double Position, bool WindowTick, int Hits)? best = null;
            var bestScore = (Hits: int.MaxValue, WindowTick: true, Crossings: int.MaxValue, Distance: double.MaxValue);
            for(int i = 0; i < shifts.Count; i++) {
                double shift = shifts[i];
                double position = original + shift;
                if(dimension.Anchors.Any(a => a.WitnessLength(position) > _options.MaxWitnessLine
                                            + _options.CoordinateTolerance)
                   || !ContourDimensionPlanner.IsLocalChainPositionValid(
                       _shape, dimension, position, _room.Dimensions, _options, allowWindowTick: true)
                   || ContourDimensionPlanner.MovesTextAcrossIgnoredWall(dimension, position, _options)) {
                    continue;
                }
                bool windowTick = ContourDimensionPlanner.MovesTickIntoWindow(dimension, position, _options);
                dimension.LinePosition = position;
                try {
                    var nearWall = TextConflictCounter.GetWallTextConflicts(dimension, _shape.Segments, _options, adjustInk);
                    if(!nearWall.IsSubsetOf(wallHits) || (adjustInk != null && nearWall.Overlaps(adjustInk))) {
                        if(adjustInk is null && i < coarseCount) {
                            shifts.Add(shift - step / 4);
                            shifts.Add(shift + step / 4);
                        }
                        continue;
                    }
                    var remaining = TextConflictCounter.GetEquipmentConflicts(dimension, _options, adjustInk);
                    var score = (remaining.Count, windowTick,
                        TextConflictCounter.CountEquipmentOnLine(dimension, position, _options), Math.Abs(shift));
                    if(score.CompareTo(bestScore) < 0 && IsImprovement(dimension, hits, remaining, problems)
                       && (adjustInk is null || !remaining.Keys.Any(adjustInk.Contains))) {
                        best = (position, windowTick, remaining.Count);
                        bestScore = score;
                    }
                } finally {
                    dimension.LinePosition = original;
                }
            }
            return best;
        }
    }

    private bool ShiftLabels(
        VirtualDimension dimension,
        Dictionary<int, ElementId> hits,
        HashSet<(VirtualDimension Dimension, int Segment)> problems) {
        bool changed = false;
        foreach(int segment in hits.Keys.ToList()) {
            dimension.TextOffsets.TryGetValue(segment, out var originalOffset);
            if(originalOffset?.Leader == true) {
                continue;
            }
            double originalAlong = originalOffset?.Along ?? 0;
            double across = originalOffset?.Across ?? 0;
            double value = dimension.ExpectedSegments[segment];
            double width = DimensionTextHelper.EstimateTextWidth(value, _options.TextSize, _options.TextWidthScale);
            double maxAlong = (value - width) / 2 - _options.CoordinateTolerance;
            foreach(double shift in Shifts(_options.TextSize / 4, _textSteps)) {
                double along = originalAlong + shift;
                if(Math.Abs(along) > maxAlong) {
                    continue;
                }
                dimension.TextOffsets[segment] = new TextOffset(along, across, TextConflictCounter.ShiftAlong);
                var remaining = TextConflictCounter.GetEquipmentConflicts(dimension, _options);
                if(!IsImprovement(dimension, hits, remaining, problems)) {
                    continue;
                }
                var equipment = hits[segment];
                hits.Remove(segment);
                changed = true;
                _room.PlanningLog.Add($"Текст {Name(dimension)} сегмент {Mm(value)}: сдвиг вдоль на "
                                      + $"{Mm(shift)} мм от оборудования {equipment}");
                break;
            }
            if(hits.ContainsKey(segment)) {
                if(originalOffset is null) {
                    dimension.TextOffsets.Remove(segment);
                } else {
                    dimension.TextOffsets[segment] = originalOffset;
                }
            }
        }
        return changed;
    }

    private bool IsImprovement(
        VirtualDimension dimension,
        Dictionary<int, ElementId> hits,
        Dictionary<int, ElementId> remaining,
        HashSet<(VirtualDimension Dimension, int Segment)> problems) {
        if(remaining.Count >= hits.Count || remaining.Keys.Any(s => !hits.ContainsKey(s))) {
            return false;
        }
        var candidateProblems = GetLayoutProblems();
        return candidateProblems.IsSubsetOf(problems)
               && !hits.Keys.Except(remaining.Keys).Any(s => candidateProblems.Contains((dimension, s)))
               && TextConflictCounter.FindConflict(dimension, dimension.LinePosition, _otherDimensions.Keys, _options,
                   d => _otherDimensions[d]) is null;
    }

    private HashSet<(VirtualDimension Dimension, int Segment)> GetLayoutProblems() {
        return TextConflictCounter.GetLayoutProblems(_room.Dimensions, _shape.ContainsShape, _options);
    }

    private static IEnumerable<double> Shifts(double step, int count) {
        for(int i = 1; i <= count; i++) {
            yield return i * step;
            yield return -i * step;
        }
    }

    private static string Name(VirtualDimension dimension) {
        return $"[{string.Join(", ", dimension.Sources)}]";
    }

    private static string Mm(double feet) {
        return UnitUtilsHelper.ConvertFromInternalValue(feet).ToString("0.#");
    }
}

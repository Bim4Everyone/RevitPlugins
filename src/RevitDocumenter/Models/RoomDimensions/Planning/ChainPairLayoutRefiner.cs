using System;
using System.Collections.Generic;
using System.Linq;

using RevitDocumenter.Models.RoomDimensions.Layout;

namespace RevitDocumenter.Models.RoomDimensions.Planning;

/// <summary>
/// Совместная раскладка двух пересекающихся цепочек, когда подпись одной из них задевает дверь.
/// Пробуем на копиях до создания первой цепочки фильтром общих размеров.
/// </summary>
internal static class ChainPairLayoutRefiner {
    // По три высоты текста в каждую сторону с шагом в четверть высоты.
    private const int _steps = 12;
    private const double _stepRatio = 0.25;
    // Сохраняем просвет от текста до стены со стороны подписи, в долях высоты текста.
    private const double _textWallGapRatio = 0.5;

    public static void Refine(
        RoomRunResult room, int maxSegments, Func<VirtualDimension, VirtualDimension, bool> tryCreate) {
        var options = room.PlanningOptions;
        if(options.TextSize * _stepRatio <= options.CoordinateTolerance
           || (options.DoorLeaves.Count == 0 && options.DoorOpeningArcs.Count == 0)) {
            return;
        }

        var chains = room.Dimensions.Where(d => d.Kind == "Chain" && !d.InvolvesInner
            && d.Status is null && d.TextIssues.Count == 0 && !d.WallThicknessSegment.HasValue
            && d.Anchors.Count > 2 && d.Anchors.Count - 1 <= maxSegments
            && d.TextOffsets.Values.All(t => !t.Leader && t.Across == 0 && t.Mode == TextConflictCounter.ShiftAlong))
            .ToList();
        if(chains.Count != 2 || !TextConflictCounter.AreCrossingChains(chains[0], chains[1])) {
            return;
        }

        // Не исключаем из проверки ни одного размера, который останется после фильтра.
        var totals = room.Dimensions.Except(chains).ToList();
        if(totals.Count == 0 || totals.Any(d => d.Status != null || d.Anchors.Count != 2
            || d.WallThicknessSegment.HasValue
            || !chains.Any(c => OverallDimensionFilter.CanReplace(c, d, options)))) {
            return;
        }
        var shape = new ContourDimensionPlanner.RoomShape(room.Contour);
        var problems = TextConflictCounter.GetLayoutProblems(chains, shape.ContainsShape, options);
        if(problems.Count != 1) {
            return;
        }
        var (target, segment) = problems.Single();
        if(!TextConflictCounter.HasDoorConflict(target, options, segment: segment)) {
            return;
        }

        var trial = new RoomRunResult(room.Contour) { PlanningOptions = options, Dimensions = chains };
        var offsets = TextConflictCounter.GetAlongOffsets(target, segment, options).ToList();
        if(offsets.Count == 0
           || offsets.Any(t => TextConflictCounter.CanPlaceAlong(target, segment, t, trial, shape))) {
            return;
        }

        var neighbor = chains.Single(c => c != target);
        var first = CopyChain(target);
        var second = CopyChain(neighbor);
        trial.Dimensions = [first, second];
        var positions = Positions(target, chains, shape, options);
        var otherPositions = Positions(neighbor, chains, shape, options);
        if(!TryPlace(trial, shape, segment, offsets, positions, otherPositions, totals)) {
            return;
        }
        if(!tryCreate(first, second)) {
            room.PlanningLog.Add("Совместная раскладка: Revit отклонил пару, сохранён исходный план");
            return;
        }

        room.Dimensions[room.Dimensions.IndexOf(target)] = first;
        room.Dimensions[room.Dimensions.IndexOf(neighbor)] = second;
        double along = first.TextOffsets.TryGetValue(segment, out var offset) ? offset.Along : 0;
        room.PlanningLog.Add($"Совместная раскладка: [{string.Join(", ", target.Sources)}] "
                             + $"на {Mm(first.LinePosition - target.LinePosition)} мм, "
                             + $"[{string.Join(", ", neighbor.Sources)}] "
                             + $"на {Mm(second.LinePosition - neighbor.LinePosition)} мм, "
                             + $"текст {Mm(target.ExpectedSegments[segment])} вдоль {Mm(along)} мм от центра, "
                             + "остальные по центру");
    }

    private static bool TryPlace(
        RoomRunResult trial, ContourDimensionPlanner.RoomShape shape, int segment,
        IReadOnlyList<TextOffset> offsets, IReadOnlyList<double> positions, IReadOnlyList<double> otherPositions,
        IReadOnlyList<VirtualDimension> totals) {
        var first = trial.Dimensions[0];
        var second = trial.Dimensions[1];
        // Сначала короткая вспомогательная линия у проблемной цепочки, затем минимальный сдвиг подписи.
        foreach(double position in positions) {
            first.LinePosition = position;
            foreach(var offset in offsets.Take(2 * _steps + 1)) {
                first.TextOffsets[segment] = offset;
                foreach(double other in otherPositions) {
                    second.LinePosition = other;
                    if(!TextConflictCounter.AreCrossingChains(first, second)
                       || !TextConflictCounter.CanPlaceAlong(first, segment, offset, trial, shape)
                       || !TextConflictCounter.IsChainPairClear(trial, shape)
                       || totals.Any(d => !trial.Dimensions.Any(c =>
                           OverallDimensionFilter.CanReplace(c, d, trial.PlanningOptions)))) {
                        continue;
                    }
                    if(offset.Along == 0) {
                        first.TextOffsets.Remove(segment);
                    }
                    return true;
                }
            }
        }
        return false;
    }

    private static List<double> Positions(
        VirtualDimension chain, List<VirtualDimension> chains,
        ContourDimensionPlanner.RoomShape shape, PlanningOptions options) {
        double step = options.TextSize * _stepRatio;
        double tolerance = options.CoordinateTolerance;
        double textSide = DimensionTextHelper.GetTextSide(chain.Direction).Dot(chain.Perpendicular);
        double band = textSide * (options.TextAllowance + options.TextSize * _textWallGapRatio - tolerance);
        int equipment = TextConflictCounter.CountEquipmentOnLine(chain, chain.LinePosition, options);
        return Enumerable.Range(-_steps, 2 * _steps + 1)
            .Select(i => chain.LinePosition + i * step)
            .Where(p => ContourDimensionPlanner.IsLocalChainPositionValid(shape, chain, p, chains, options)
                        && shape.ContainsBand(chain, Math.Min(p, p + band), Math.Max(p, p + band))
                        && !ContourDimensionPlanner.MovesTextAcrossIgnoredWall(chain, p, options)
                        && TextConflictCounter.CountEquipmentOnLine(chain, p, options) <= equipment)
            .Select(p => (Position: p, Length: chain.Anchors.Max(a => a.WitnessLength(p))))
            .Where(c => c.Length <= options.MaxWitnessLine + tolerance)
            .OrderBy(c => c.Length)
            .ThenBy(c => Math.Abs(c.Position - chain.LinePosition))
            .Select(c => c.Position).ToList();
    }

    private static VirtualDimension CopyChain(VirtualDimension source) {
        return new VirtualDimension {
            Id = source.Id,
            Kind = source.Kind,
            SourceLoopIndex = source.SourceLoopIndex,
            Direction = source.Direction,
            Side = source.Side,
            ContourPosition = source.ContourPosition,
            LinePosition = source.LinePosition,
            Z = source.Z,
            Anchors = source.Anchors,
            Sources = source.Sources
        };
    }

    private static string Mm(double value) {
        return UnitUtilsHelper.ConvertFromInternalValue(value).ToString("0.#");
    }
}

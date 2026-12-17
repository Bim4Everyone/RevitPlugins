using System;
using System.Linq;

using Autodesk.Revit.DB;

using RevitDocumenter.Models.RoomDimensions.Contours;
using RevitDocumenter.Models.RoomDimensions.Geometry;

namespace RevitDocumenter.Models.RoomDimensions.Planning;

/// <summary>
/// Уточняет положение одиночных размеров после отбора дублей и размещения проёмов.
/// </summary>
internal static class SingleDimensionLayoutRefiner {
    // Проверяем перенос внутрь до трёх высот текста с шагом в одну восьмую его высоты.
    private const int _steps = 24;
    private const double _stepRatio = 0.125;

    public static void RefineVertical(RoomRunResult room, Func<VirtualDimension, double, bool> tryCreate) {
        var options = room.PlanningOptions;
        for(int i = 0; i < room.Dimensions.Count; i++) {
            var original = room.Dimensions[i];
            var vertical = GetVerticalDimension(room, original);
            if(vertical is null || TextConflictCounter.FindConflict(vertical, vertical.LinePosition,
                    room.Dimensions.Where(d => d != original), options) != null) {
                continue;
            }
            string name = string.Join(", ", original.Sources);
            if(tryCreate(vertical, original.Max - original.Min)) {
                room.Dimensions[i] = vertical;
                room.PlanningLog.Add($"Размер [{name}] построен вертикально по граням исходных элементов");
            } else {
                room.PlanningLog.Add($"Размер [{name}]: проба по граням отклонена, сохранены привязки к рёбрам");
            }
        }
    }

    public static void Refine(
        RoomRunResult room,
        Func<VirtualDimension, (VirtualDimension Dimension, int Segment, TextOffset Previous)?, bool> tryCreate) {
        var options = room.PlanningOptions;
        double step = options.TextSize * _stepRatio;
        if(step <= options.CoordinateTolerance
           || (options.DoorLeaves.Count == 0 && options.DoorOpeningArcs.Count == 0)) {
            return;
        }

        var shape = new ContourDimensionPlanner.RoomShape(room.Contour);
        var candidates = room.Dimensions.Where(d => d.Kind == "Contour" && !d.InvolvesInner
                && d.Anchors.Count == 2 && d.Status is null && CanMoveText(d, 0)
                && TextConflictCounter.HasDoorConflict(d, options)).ToList();
        foreach(var dimension in candidates.Where(d => TextConflictCounter.HasDoorConflict(d, options))) {
            TryRefine(room, dimension, shape, step, tryCreate);
        }
        // После переноса соседних линий может освободиться место для полки у короткого размера.
        foreach(var dimension in candidates.Where(d => d.Status is null && d.TextOffsets.Count == 0
                    && TextConflictCounter.HasDoorConflict(d, options))) {
            TextConflictCounter.TryPlaceDoorLeader(dimension, room, shape);
        }
    }

    // По двум рёбрам Revit восстанавливает уклон между ними даже при заданной вертикали.
    // После отбора дублей пробуем горизонтальные следы граней тех же элементов на копии размера.
    private static VirtualDimension GetVerticalDimension(RoomRunResult room, VirtualDimension dimension) {
        if(dimension.Kind != "Contour" || dimension.InvolvesInner || dimension.Anchors.Count != 2
           || dimension.Status != null || dimension.TextOffsets.Count != 0
           || dimension.Direction.Y >= 0 || Math.Abs(dimension.Direction.X) > 0.005) {
            return null;
        }
        var a = dimension.Anchors[0];
        var b = dimension.Anchors[1];
        var points = room.Contour.Outer.Points;
        if(points.FirstOrDefault(p => p.Index == a.ElementIndex) is not { } upper
           || points.FirstOrDefault(p => p.Index == b.ElementIndex) is not { } lower
           || Math.Abs(upper.Location.X - lower.Location.X) > UnitUtilsHelper.ConvertToInternalValue(0.5)) {
            return null;
        }
        var lowerFace = GetFace(lower);
        var upperFace = GetFace(upper);
        if(lowerFace is null || upperFace is null) {
            return null;
        }
        var vertical = new Point2D(0, 1);
        var perpendicular = vertical.PerpendicularLeft();
        var middle = dimension.Direction * ((dimension.Min + dimension.Max) / 2)
                     + dimension.Perpendicular * dimension.LinePosition;
        return new VirtualDimension {
            Id = dimension.Id,
            SourceLoopIndex = dimension.SourceLoopIndex,
            Sources = dimension.Sources,
            Z = dimension.Z,
            Side = dimension.Side,
            Direction = vertical,
            LinePosition = -middle.X,
            ContourPosition = -(upper.Location.X + lower.Location.X) / 2,
            Anchors = [
                ContourDimensionPlanner.CreateAnchor(lowerFace, lower.Location.Y, b.LoopIndex, perpendicular),
                ContourDimensionPlanner.CreateAnchor(upperFace, upper.Location.Y, a.LoopIndex, perpendicular)
            ]
        };

        static ContourLine GetFace(ContourPoint point) {
            return new[] { point.Previous, point.Next }.FirstOrDefault(line =>
                line?.Reference?.ElementReferenceType == ElementReferenceType.REFERENCE_TYPE_SURFACE
                && line.Reference.ElementId == point.Reference.ElementId
                && !line.IsArc && Math.Abs(line.Segment.Direction.Y) <= 1e-6);
        }
    }

    private static void TryRefine(
        RoomRunResult room, VirtualDimension dimension, ContourDimensionPlanner.RoomShape shape, double step,
        Func<VirtualDimension, (VirtualDimension Dimension, int Segment, TextOffset Previous)?, bool> tryCreate) {
        var options = room.PlanningOptions;
        var baseline = TextConflictCounter.GetLayoutProblems(room.Dimensions, shape.ContainsShape, options);
        double original = dimension.LinePosition;
        dimension.TextOffsets.TryGetValue(0, out var originalOffset);
        int equipmentOnLine = TextConflictCounter.CountEquipmentOnLine(dimension, original, options);
        int bestProblems = baseline.Count;
        double bestPosition = original;
        TextOffset bestOffset = null;
        (VirtualDimension Dimension, int Segment, TextOffset Previous, TextOffset Offset)? bestNeighbor = null;

        for(int i = 1; i <= _steps && bestProblems > 0; i++) {
            double position = original + dimension.SideSign * i * step;
            if(!ContourDimensionPlanner.IsLocalChainPositionValid(shape, dimension, position, room.Dimensions, options)
               || ContourDimensionPlanner.MovesTextAcrossIgnoredWall(dimension, position, options)
               || dimension.Anchors.Any(a => a.WitnessLength(position) > options.MaxWitnessLine
                                                                           + options.CoordinateTolerance)
               || TextConflictCounter.CountEquipmentOnLine(dimension, position, options) > equipmentOnLine) {
                continue;
            }

            var affected = TextConflictCounter.GetAffectedDimensions(dimension, position, room.Dimensions, options);
            var neighbors = room.Dimensions.Where(d => d != dimension && affected.Contains(d)
                && (d.Kind is "Contour" or "Chain") && !d.InvolvesInner
                && (d.Status is null or "Ok") && d.TextIssues.Count == 0)
                .SelectMany(d => Enumerable.Range(0, d.Anchors.Count - 1)
                .Where(segment => baseline.Contains((d, segment)) && CanMoveText(d, segment))
                .Select(segment => (Dimension: d, Segment: segment))).ToList();

            dimension.LinePosition = position;
            foreach(var offset in TextConflictCounter.GetAlongOffsets(dimension, 0, options)) {
                dimension.TextOffsets[0] = offset;
                if(TextConflictCounter.HasDoorConflict(dimension, options, withMargin: true)) {
                    continue;
                }
                Consider(offset, null);
                foreach(var (other, segment) in neighbors) {
                    other.TextOffsets.TryGetValue(segment, out var previous);
                    foreach(var next in TextConflictCounter.GetAlongOffsets(other, segment, options)) {
                        if(TextConflictCounter.CanPlaceAlong(other, segment, next, room, shape)) {
                            other.TextOffsets[segment] = next;
                            Consider(offset, (other, segment, previous, next));
                        }
                    }
                    RestoreOffset(other, segment, previous);
                }
                if(bestProblems == 0) {
                    break;
                }
            }
            dimension.LinePosition = original;
            RestoreOffset(dimension, 0, originalOffset);
        }

        if(bestOffset is null) {
            return;
        }
        dimension.LinePosition = bestPosition;
        dimension.TextOffsets[0] = bestOffset;
        if(bestNeighbor is { } neighbor) {
            neighbor.Dimension.TextOffsets[neighbor.Segment] = neighbor.Offset;
        }
        if(!tryCreate(dimension,
                bestNeighbor is { } change ? (change.Dimension, change.Segment, change.Previous) : null)) {
            dimension.LinePosition = original;
            RestoreOffset(dimension, 0, originalOffset);
            if(bestNeighbor is { } rejected) {
                RestoreOffset(rejected.Dimension, rejected.Segment, rejected.Previous);
            }
            return;
        }
        double shift = UnitUtilsHelper.ConvertFromInternalValue(Math.Abs(bestPosition - original));
        double along = UnitUtilsHelper.ConvertFromInternalValue(bestOffset.Along);
        room.PlanningLog.Add($"Размер [{string.Join(", ", dimension.Sources)}]: перенос линии от двери "
                             + $"на {shift:0.#} мм внутрь, текст вдоль на {along:0.#} мм");
        if(bestNeighbor is { } moved) {
            double displacement = UnitUtilsHelper.ConvertFromInternalValue(
                moved.Offset.Along - (moved.Previous?.Along ?? 0));
            room.PlanningLog.Add($"Размер [{string.Join(", ", moved.Dimension.Sources)}], сегмент {moved.Segment + 1}: "
                                 + $"сдвиг соседней подписи вдоль на {displacement:0.#} мм");
        }

        void Consider(TextOffset offset,
            (VirtualDimension Dimension, int Segment, TextOffset Previous, TextOffset Offset)? neighbor) {
            if(bestProblems == 0 || !TextConflictCounter.CanPlaceAlong(dimension, 0, offset, room, shape)) {
                return;
            }
            var problems = TextConflictCounter.GetLayoutProblems(room.Dimensions, shape.ContainsShape, options);
            if(problems.Count < bestProblems && problems.IsSubsetOf(baseline) && !problems.Contains((dimension, 0))) {
                bestProblems = problems.Count;
                bestPosition = dimension.LinePosition;
                bestOffset = offset;
                bestNeighbor = neighbor;
            }
        }
    }

    private static bool CanMoveText(VirtualDimension dimension, int segment) {
        return !dimension.TextOffsets.TryGetValue(segment, out var offset)
               || (!offset.Leader && offset.Across == 0 && offset.Mode == TextConflictCounter.ShiftAlong);
    }

    private static void RestoreOffset(VirtualDimension dimension, int segment, TextOffset offset) {
        if(offset is null) {
            dimension.TextOffsets.Remove(segment);
        } else {
            dimension.TextOffsets[segment] = offset;
        }
    }
}

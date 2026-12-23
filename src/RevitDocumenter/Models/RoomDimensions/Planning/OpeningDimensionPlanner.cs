using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

namespace RevitDocumenter.Models.RoomDimensions.Planning;

/// <summary>
/// Размещает цепочку проёмов у стены и сохраняет следующий ярус для размера стены.
/// </summary>
internal static class OpeningDimensionPlanner {
    // При тесной раскладке проверяем полушаги двух ярусов от первого положения.
    private const int _extraHalfTiers = 4;
    private const int _crossingLineAttempts = 3;
    private const double _wallEndTolerance = 1.0 / 304.8;

    internal sealed class Opening {
        public Opening(ElementId id, DimensionAnchor start, DimensionAnchor end, bool opensIntoRoom, bool isDoor) {
            Id = id;
            Start = start;
            End = end;
            OpensIntoRoom = opensIntoRoom;
            IsDoor = isDoor;
        }

        public ElementId Id { get; }
        public DimensionAnchor Start { get; }
        public DimensionAnchor End { get; }
        public bool OpensIntoRoom { get; }
        public bool IsDoor { get; }
    }

    internal sealed class WallSide {
        public WallSide(RoomRunResult room, VirtualDimension wallDimension, IReadOnlyList<Opening> openings) {
            Room = room;
            WallDimension = wallDimension;
            Openings = openings;
        }

        public RoomRunResult Room { get; }
        public VirtualDimension WallDimension { get; }
        public IReadOnlyList<Opening> Openings { get; }
    }

    public static void Place(
        IEnumerable<WallSide> wallSides,
        Func<RoomRunResult, VirtualDimension, bool> verifyDimension) {
        var placed = new HashSet<ElementId>();
        var sides = wallSides.OrderBy(s => s.Openings.Count(o => o.OpensIntoRoom))
            .ThenByDescending(s => Math.Abs(s.Room.Contour.Outer.SignedArea)
                                   - s.Room.Contour.Inners.Sum(l => Math.Abs(l.SignedArea))).ToList();
        foreach(var side in sides) {
            var openings = side.Openings.Where(o => !placed.Contains(o.Id)).OrderBy(o => o.Start.Coordinate).ToList();
            if(openings.Count == 0) {
                continue;
            }
            string openingsText = string.Join(", ", openings.Select(o => o.Id));
            if(TryPlace(side, openings, verifyDimension)) {
                placed.UnionWith(openings.Select(o => o.Id));
                side.Room.PlanningLog.Add($"Цепочка проёмов {openingsText}: первый ярус стены "
                                          + $"[{string.Join(", ", side.WallDimension.Sources)}]");
            } else {
                side.Room.PlanningLog.Add($"Цепочка проёмов {openingsText}: первый ярус недоступен");
            }
        }

        // Сначала ищем сторону, где можно оставить общий размер за дверным рядом.
        foreach(var side in sides) {
            var total = FindTotal(side);
            if(total is null) {
                continue;
            }
            foreach(var door in side.Openings.OrderBy(o => o.Start.Coordinate)
                        .Where(o => o.IsDoor && !placed.Contains(o.Id))) {
                if(TryOppositePier(side, door) || TryPlaceDoor(side, door, verifyDimension, total)) {
                    placed.Add(door.Id);
                }
            }
        }

        // Отдельный ряд нужен только после проверки полной цепочки с обеих сторон стены.
        foreach(var side in sides) {
            foreach(var door in side.Openings.Where(o => o.IsDoor && !placed.Contains(o.Id))) {
                if(TryPlaceDoor(side, door, verifyDimension)) {
                    placed.Add(door.Id);
                } else {
                    side.Room.PlanningLog.Add($"Дверь {door.Id}: отдельный ряд с этой стороны не размещён");
                }
            }
        }

        static VirtualDimension FindTotal(WallSide side) {
            return side.Room.Dimensions.FirstOrDefault(d => d.Kind == "Contour" && d.Anchors.Count == 2
                && d.Sources.Contains(side.WallDimension.Sources[0])
                && HasWallSpan(d, side.WallDimension, _wallEndTolerance));
        }

        // Перед повторным переносом общего размера проверяем простенок с другой стороны стены.
        bool TryOppositePier(WallSide side, Opening door) {
            if(side.Openings.Count < 2 || !side.Room.Dimensions.Any(d => d.Kind == "Openings"
               && d.Sources.Contains(side.WallDimension.Sources[0]))) {
                return false;
            }
            var other = sides.FirstOrDefault(s => s.Room != side.Room && s.Openings.Count == 1
                && s.Openings[0].Id == door.Id);
            return other != null && TryPlaceDoor(other, other.Openings[0], verifyDimension,
                FindTotal(other), withPierOnly: true);
        }
    }

    internal static bool IsWithinWallSpan(VirtualDimension basis, double coordinate) {
        return coordinate >= basis.Min - _wallEndTolerance && coordinate <= basis.Max + _wallEndTolerance;
    }

    internal static List<DimensionAnchor> GetChainAnchors(
        VirtualDimension basis, IEnumerable<DimensionAnchor> jambs) {
        var anchors = jambs.ToList();
        // Если откос совпадает с краем стены, его привязка образует первый или последний штрих.
        if(anchors[0].Coordinate - basis.Min > _wallEndTolerance) {
            anchors.Insert(0, basis.Anchors[0]);
        }
        if(basis.Max - anchors[anchors.Count - 1].Coordinate > _wallEndTolerance) {
            anchors.Add(basis.Anchors[basis.Anchors.Count - 1]);
        }
        return anchors;
    }

    private static VirtualDimension CreateChain(
        VirtualDimension basis, List<DimensionAnchor> anchors, IEnumerable<Opening> openings) {
        return new VirtualDimension {
            Kind = "Openings",
            Direction = basis.Direction,
            Side = basis.Side,
            LinePosition = basis.LinePosition,
            ContourPosition = basis.ContourPosition,
            Z = basis.Z,
            SourceLoopIndex = basis.SourceLoopIndex,
            Anchors = anchors,
            Sources = [..basis.Sources, ..openings.Select(o => $"Проём {o.Id}")]
        };
    }

    private static bool TryPlaceDoor(
        WallSide side, Opening door, Func<RoomRunResult, VirtualDimension, bool> verifyDimension,
        VirtualDimension total = null, bool withPierOnly = false) {
        var room = side.Room;
        var options = room.PlanningOptions;
        var basis = side.WallDimension;
        var shape = new ContourDimensionPlanner.RoomShape(room.Contour);
        var baseline = TextConflictCounter.GetLayoutProblems(room.Dimensions, shape.ContainsShape, options);
        var original = ChainLayoutRefiner.Capture(room.Dimensions);
        foreach(var anchors in GetDoorAnchors(side, door)) {
            if(withPierOnly && anchors.Count == 2) {
                continue;
            }
            var chain = CreateChain(basis, anchors, [door]);
            // Если дверь занимает весь пролёт, размер стены уже показывает ту же ширину.
            if(anchors.Count == 2 && room.Dimensions.Any(d => SameDirection(d, chain)
               && d.Sources.Contains(basis.Sources[0]) && HasWallSpan(d, chain, _wallEndTolerance))) {
                room.PlanningLog.Add($"Дверь {door.Id}: ширина уже указана в размере стены");
                return true;
            }
            List<VirtualDimension> layout = [..room.Dimensions, chain];
            // Для одной ширины у уступа достаточно бокового запаса в половину высоты текста.
            double clearance = anchors.Count == 2 ? Math.Min(options.Offset, options.TextSize / 2) : options.Offset;
            foreach(double position in GetDoorPositions(basis, anchors.Count == 2, options)) {
                if(total != null && (position - total.LinePosition) * chain.SideSign
                   > options.TextSize / 2 + options.CoordinateTolerance) {
                    break;
                }
                chain.LinePosition = basis.LinePosition;
                // У отдельного ряда разрешаем штрих в окне. Общий запрет для всей линии проверяет IsFit.
                if(total != null && ContourDimensionPlanner.MovesTickIntoWindow(chain, position, options)) {
                    continue;
                }
                chain.LinePosition = position;
                var log = new List<string>();
                bool accepted = false;
                try {
                    if(total != null && !MakeRoomForDoor(room, shape, chain, total, log)) {
                        continue;
                    }
                    if(!IsFit(shape, chain, position, room.Dimensions, options, clearance)) {
                        continue;
                    }
                    chain.TextOffsets.Clear();
                    if(!PlaceDoorText(layout, chain, log)) {
                        continue;
                    }
                    if(total != null && anchors.Count == 2 && chain.TextOffsets.TryGetValue(0, out var offset)
                       && offset.Mode != TextConflictCounter.ShiftAlong) {
                        continue;
                    }
                    accepted = verifyDimension(room, chain);
                    if(!accepted) {
                        break;
                    }
                } finally {
                    if(!accepted) {
                        ChainLayoutRefiner.Restore(original);
                    }
                }
                chain.Id = room.Dimensions.Count == 0 ? 0 : room.Dimensions.Max(d => d.Id) + 1;
                if(total != null && HasWallSpan(total, chain, _wallEndTolerance)) {
                    chain.OpeningWallTotal = total;
                }
                room.Dimensions.Add(chain);
                room.PlanningLog.AddRange(log);
                room.PlanningLog.Add($"Дверь {door.Id}: отдельный ряд, сегментов {anchors.Count - 1}");
                return true;
            }
        }
        return false;

        bool PlaceDoorText(List<VirtualDimension> layout, VirtualDimension chain, List<string> log) {
            var movable = NewProblems(layout).Select(p => p.Dimension).ToHashSet();
            movable.Add(chain);
            TextConflictCounter.Place(layout, shape.ContainsShape, shape.Segments, options, log, movable);
            foreach(var (dimension, segment) in NewProblems(layout)) {
                var offset = TextConflictCounter.FindAlongPrintOffset(dimension, segment, layout, shape, options);
                if(offset is null && dimension == chain) {
                    offset = TextConflictCounter.FindOpeningEndLeader(chain, segment, layout, shape, options);
                }
                if(offset != null) {
                    dimension.TextOffsets[segment] = offset;
                }
            }
            return !NewProblems(layout).Any();
        }

        IEnumerable<(VirtualDimension Dimension, int Segment)> NewProblems(List<VirtualDimension> layout) {
            return TextConflictCounter.GetLayoutProblems(layout, shape.ContainsShape, options).Except(baseline);
        }
    }

    private static bool MakeRoomForDoor(
        RoomRunResult room, ContourDimensionPlanner.RoomShape shape, VirtualDimension chain,
        VirtualDimension total, List<string> log) {
        var options = room.PlanningOptions;
        double step = Math.Max(options.TierStep, options.TextSize + options.TextGap);
        double target = chain.LinePosition + chain.SideSign * step;
        double shift = (target - total.LinePosition) * chain.SideSign;
        if(shift <= options.CoordinateTolerance) {
            return true;
        }
        // Соседний габарит можно отодвинуть на недостающую часть шага без каскада переносов.
        var blockers = room.Dimensions.Where(d => d != total && SameDirection(d, total)
            && Math.Min(d.Max, total.Max) - Math.Max(d.Min, total.Min) > options.CoordinateTolerance
            && (d.LinePosition - total.LinePosition) * chain.SideSign > 0
            && (d.LinePosition - target) * chain.SideSign < step - options.CoordinateTolerance).ToList();
        if(blockers.Count > 1) {
            return false;
        }
        // Без препятствия обычную пару ярусов уже проверили в TryPlace.
        bool windowTick = ContourDimensionPlanner.MovesTickIntoWindow(total, target, options);
        if(blockers.Count == 0 && !windowTick) {
            return false;
        }
        if(blockers.Count == 1) {
            var neighbor = blockers[0];
            double next = target + chain.SideSign * step;
            if(neighbor.Kind != "Contour" || Math.Abs(next - neighbor.LinePosition) > options.TextSize
               || ContourDimensionPlanner.MovesTextAcrossIgnoredWall(neighbor, next, options)
               || !IsFit(shape, neighbor, next, room.Dimensions, options)) {
                return false;
            }
            neighbor.LinePosition = next;
            neighbor.TextOffsets.Clear();
            log.Add($"Для ряда проёма сдвинут соседний размер [{string.Join(", ", neighbor.Sources)}]");
        }
        // Только для габарита той же стены допускаем засечку у окна на поперечной границе.
        if(total.Anchors.Any(a => a.WitnessLength(target) > options.MaxWitnessLine + options.CoordinateTolerance)
           || ContourDimensionPlanner.MovesTextAcrossIgnoredWall(total, target, options)
           || !ContourDimensionPlanner.IsLocalChainPositionValid(
               shape, total, target, room.Dimensions, options, allowWindowTick: true)) {
            return false;
        }
        total.LinePosition = target;
        total.TextOffsets.Clear();
        log.Add($"Общий размер [{total.Sources[0]}] отнесён за ряд проёма на "
                + $"{UnitUtilsHelper.ConvertFromInternalValue(shift):0.#} мм"
                + (windowTick ? ", крайняя засечка в границах окна" : ""));
        return true;
    }

    private static IEnumerable<double> GetDoorPositions(
        VirtualDimension basis, bool widthOnly, PlanningOptions options) {
        double step = Math.Max(options.TierStep, options.TextSize + options.TextGap);
        if(!widthOnly) {
            for(int i = 0; i <= 2 * _extraHalfTiers; i++) {
                yield return basis.LinePosition + basis.SideSign * i * step / 4;
            }
            yield break;
        }
        // Для двух откосов проверяем три яруса с шагом в восьмую часть яруса.
        const int subdivisions = 8;
        for(int i = 0; i <= 3 * subdivisions; i++) {
            double distance = options.Offset + i * step / subdivisions;
            if(distance > options.MaxWitnessLine + options.CoordinateTolerance) {
                yield break;
            }
            yield return basis.ContourPosition + basis.SideSign * distance;
        }
    }

    private static IEnumerable<List<DimensionAnchor>> GetDoorAnchors(WallSide side, Opening door) {
        var basis = side.WallDimension;
        var anchors = GetChainAnchors(basis, [door.Start, door.End]);
        if(side.Openings.Count == 1 && anchors.Count > 2) {
            yield return anchors;
            if(anchors.Count == 4) {
                yield return [anchors[0], door.Start, door.End];
                yield return [door.Start, door.End, anchors[3]];
            }
        }
        yield return [door.Start, door.End];
    }

    private static bool TryPlace(
        WallSide side, List<Opening> openings, Func<RoomRunResult, VirtualDimension, bool> verifyDimension) {
        var room = side.Room;
        var basis = side.WallDimension;
        var options = room.PlanningOptions;
        var anchors = GetChainAnchors(basis, openings.SelectMany(o => new[] { o.Start, o.End }));
        // Если проём занимает весь пролёт, размер стены уже показывает ту же ширину.
        if(anchors.Count < 3 || anchors.Zip(anchors.Skip(1), (a, b) => b.Coordinate - a.Coordinate)
            .Any(gap => gap <= options.CoordinateTolerance)) {
            return false;
        }
        var chain = CreateChain(basis, anchors, openings);
        var shape = new ContourDimensionPlanner.RoomShape(room.Contour);
        var baseline = TextConflictCounter.GetLayoutProblems(room.Dimensions, shape.ContainsShape, options);
        double step = Math.Max(options.TierStep, options.TextSize + options.TextGap);
        var matching = room.Dimensions.Where(d => d.Kind != "Overall" && d.Kind != "Openings"
            && SameDirection(d, basis) && HasWallSpan(d, basis, options.CoordinateTolerance)).ToList();
        var existing = matching.Where(d => d.SideSign == basis.SideSign)
            .OrderBy(d => Math.Abs(d.LinePosition - basis.LinePosition)).FirstOrDefault();
        var total = existing ?? basis;
        var replaced = existing ?? matching.FirstOrDefault(d => d.Anchors.Count == 2
            && (options.DuplicateMaxDistance <= 0
                || Math.Abs(d.LinePosition - (basis.LinePosition + basis.SideSign * step))
                <= options.DuplicateMaxDistance + options.CoordinateTolerance));
        var others = room.Dimensions.Where(d => d != replaced).ToList();
        List<VirtualDimension> layout = [..others, chain, total];
        var movable = new HashSet<VirtualDimension> { chain, total };
        double original = total.LinePosition;
        double firstTier = basis.LinePosition;
        var originalOffsets = total.TextOffsets.ToList();
        (VirtualDimension Dimension, int Segment, TextOffset Offset)? neighborText = null;
        bool accepted = false;
        try {
            var log = FindOpeningTier(allowNeighborShift: false) ?? FindOpeningTier(allowNeighborShift: true);
            if(log is null || !verifyDimension(room, chain)) {
                return false;
            }
            PreferCenteredOpeningText(shape, chain, layout, options, log);
            if(total.Anchors.Count == 2 && Math.Abs(chain.Min - total.Min) <= _wallEndTolerance
                                        && Math.Abs(chain.Max - total.Max) <= _wallEndTolerance) {
                chain.OpeningWallTotal = total;
            }
            AddDimensions(room, chain, total, replaced, log);
            accepted = true;
            return true;
        } finally {
            if(!accepted) {
                RestoreTotal();
                RestoreNeighborText();
            }
        }

        List<string> FindOpeningTier(bool allowNeighborShift) {
            for(int i = 0; i <= _extraHalfTiers; i++) {
                RestoreTotal();
                chain.LinePosition = firstTier + chain.SideSign * i * step / 2;
                if(!IsFirstTier(chain, others, options)
                   || !IsFit(shape, chain, chain.LinePosition, others, options)) {
                    continue;
                }
                var log = PlaceWallDimension(allowNeighborShift);
                if(log != null) {
                    return log;
                }
            }
            return null;
        }

        List<string> PlaceWallDimension(bool allowNeighborShift) {
            // Сначала проверяем увеличенный просвет над подписями. В тесном месте оставляем обычный ярус.
            var targets = new[] { options.PreferredOverallTierStep, step }
                .Select(gap => chain.LinePosition + chain.SideSign * gap)
                .Select(position => existing != null && (original - position) * chain.SideSign > 0
                    ? original : position)
                .Distinct();
            foreach(double target in targets) {
                RestoreTotal();
                if(!IsFit(shape, total, target, others, options)) {
                    continue;
                }
                total.LinePosition = target;
                chain.TextOffsets.Clear();
                if(Math.Abs(target - original) > options.CoordinateTolerance) {
                    total.TextOffsets.Clear();
                }
                var log = new List<string>();
                TextConflictCounter.Place(layout, shape.ContainsShape, shape.Segments, options, log, movable);
                var problems = TextConflictCounter.GetLayoutProblems(layout, shape.ContainsShape, options);
                if(problems.IsSubsetOf(baseline)) {
                    return log;
                }
                if(allowNeighborShift && TryShiftNeighborText(problems, log)) {
                    return log;
                }
            }
            return null;
        }

        bool TryShiftNeighborText(HashSet<(VirtualDimension Dimension, int Segment)> problems, List<string> log) {
            var added = problems.Except(baseline).Take(2).ToList();
            if(added.Count != 1 || movable.Contains(added[0].Dimension)) {
                return false;
            }
            var (neighbor, segment) = added[0];
            var offset = TextConflictCounter.FindAlongPrintOffset(neighbor, segment, layout, shape, options);
            if(offset is null) {
                return false;
            }
            neighbor.TextOffsets.TryGetValue(segment, out var previous);
            neighborText = (neighbor, segment, previous);
            neighbor.TextOffsets[segment] = offset;
            if(!TextConflictCounter.GetLayoutProblems(layout, shape.ContainsShape, options).IsSubsetOf(baseline)) {
                RestoreNeighborText();
                return false;
            }
            double shift = UnitUtilsHelper.ConvertFromInternalValue(offset.Along - (previous?.Along ?? 0));
            log.Add($"Размер [{string.Join(", ", neighbor.Sources)}], сегмент {segment + 1}: "
                    + $"сдвиг текста вдоль линии на {shift:0.#} мм для цепочки проёмов");
            return true;
        }

        void RestoreNeighborText() {
            if(neighborText is not { } originalText) {
                return;
            }
            var (neighbor, segment, offset) = originalText;
            if(offset is null) {
                neighbor.TextOffsets.Remove(segment);
            } else {
                neighbor.TextOffsets[segment] = offset;
            }
            neighborText = null;
        }

        void RestoreTotal() {
            total.LinePosition = original;
            total.TextOffsets.Clear();
            foreach(var offset in originalOffsets) {
                total.TextOffsets.Add(offset.Key, offset.Value);
            }
        }
    }

    private static void PreferCenteredOpeningText(
        ContourDimensionPlanner.RoomShape shape, VirtualDimension chain, List<VirtualDimension> layout,
        PlanningOptions options, List<string> log) {
        if(chain.TextOffsets.Count == 0) {
            return;
        }
        var perpendicular = layout.Where(d => d.Anchors.Count == 2 && !d.InvolvesInner
            && (d.Kind == "Contour" || d.Kind == "Overall")
            && Math.Abs(d.Direction.Dot(chain.Direction)) <= 1e-6);
        var crossings = TextConflictCounter.GetLinesCrossingDefaultText(
                chain, chain.TextOffsets.Keys, perpendicular, options)
            .GroupBy(c => c.Line).ToList();
        foreach(var group in crossings) {
            if(TryMoveCrossingLine(shape, chain, group.Key, group.Select(c => c.Segment).ToList(), layout, options, log)) {
                return;
            }
        }
    }

    private static bool TryMoveCrossingLine(
        ContourDimensionPlanner.RoomShape shape, VirtualDimension chain, VirtualDimension crossing,
        List<int> segments, List<VirtualDimension> layout, PlanningOptions options, List<string> log) {
        double start = crossing.LinePosition;
        var crossingOffsets = crossing.TextOffsets.ToList();
        var chainOffsets = new Dictionary<int, TextOffset>(chain.TextOffsets);
        var baseline = TextConflictCounter.GetLayoutProblems(layout, shape.ContainsShape, options);
        bool accepted = false;
        try {
            foreach(double distance in GetDistances()) {
                Restore();
                double shift = crossing.SideSign * distance;
                double position = start + shift;
                if(distance <= options.CoordinateTolerance || !IsFit(shape, crossing, position, layout, options)) {
                    continue;
                }

                crossing.LinePosition = position;
                if(TextConflictCounter.GetLinesCrossingDefaultText(chain, segments, [crossing], options).Any()) {
                    continue;
                }
                crossing.TextOffsets.Clear();
                foreach(int segment in segments) {
                    chain.TextOffsets.Remove(segment);
                }
                var trialLog = new List<string>();
                TextConflictCounter.Place(layout, shape.ContainsShape, shape.Segments, options, trialLog,
                    new HashSet<VirtualDimension> { chain, crossing });
                if(crossing.TextOffsets.Count > 0 || segments.Any(chain.TextOffsets.ContainsKey)
                   || chain.TextOffsets.Keys.Any(s => !chainOffsets.ContainsKey(s))
                   || !TextConflictCounter.GetLayoutProblems(layout, shape.ContainsShape, options).IsSubsetOf(baseline)) {
                    continue;
                }

                for(int n = 0; n < log.Count; n++) {
                    log[n] = "До переноса: " + log[n];
                }
                log.Add($"Размер [{string.Join(", ", crossing.Sources)}]: перенос линии на "
                        + $"{UnitUtilsHelper.ConvertFromInternalValue(shift):0.#} мм для текста проёма");
                log.AddRange(trialLog);
                accepted = true;
                return true;
            }
            return false;
        } finally {
            if(!accepted) {
                Restore();
            }
        }

        IEnumerable<double> GetDistances() {
            double tier = Math.Max(options.TierStep, options.TextSize);
            double step = options.TextSize / 4;
            // Если полный шаг заводит засечку в окно, проверяем свободное место перед откосом.
            if(step > options.CoordinateTolerance && ContourDimensionPlanner.MovesTickIntoWindow(
                   crossing, start + crossing.SideSign * tier, options)) {
                // Оставляем до границы окна ещё половину высоты текста под наклонный штрих.
                double tick = options.TextSize / 2 - 2 * options.CoordinateTolerance;
                for(double distance = step; distance < tier - options.CoordinateTolerance; distance += step) {
                    double end = start + crossing.SideSign * (distance + tick);
                    if(ContourDimensionPlanner.MovesTickIntoWindow(crossing, end, options)) {
                        break;
                    }
                    yield return distance;
                }
            }
            for(int i = 0; i < _crossingLineAttempts; i++) {
                yield return tier + i * step;
            }
        }

        void Restore() {
            crossing.LinePosition = start;
            crossing.TextOffsets.Clear();
            foreach(var offset in crossingOffsets) {
                crossing.TextOffsets.Add(offset.Key, offset.Value);
            }
            chain.TextOffsets.Clear();
            foreach(var offset in chainOffsets) {
                chain.TextOffsets.Add(offset.Key, offset.Value);
            }
        }
    }

    private static void AddDimensions(
        RoomRunResult room, VirtualDimension chain, VirtualDimension total, VirtualDimension replaced,
        List<string> log) {
        int nextId = room.Dimensions.Count == 0 ? 0 : room.Dimensions.Max(d => d.Id) + 1;
        chain.Id = nextId;
        total.Id = replaced?.Id ?? nextId + 1;
        if(replaced is not null) {
            room.Dimensions[room.Dimensions.IndexOf(replaced)] = total;
        } else {
            room.Dimensions.Add(total);
        }
        room.Dimensions.Add(chain);
        room.PlanningLog.AddRange(log);
    }

    private static bool IsFirstTier(
        VirtualDimension chain, List<VirtualDimension> dimensions, PlanningOptions options) {
        return dimensions.Where(d => SameDirection(d, chain)
                                     && Math.Min(d.Max, chain.Max) - Math.Max(d.Min, chain.Min)
                                     > options.CoordinateTolerance)
            .All(d => (d.LinePosition - chain.LinePosition) * chain.SideSign
                      >= options.TierStep - options.CoordinateTolerance);
    }

    private static bool IsFit(
        ContourDimensionPlanner.RoomShape shape, VirtualDimension dimension, double position,
        List<VirtualDimension> dimensions, PlanningOptions options, double? minimumOffset = null) {
        return dimension.Anchors.All(a => a.WitnessLength(position)
                                         <= options.MaxWitnessLine + options.CoordinateTolerance)
               && ContourDimensionPlanner.IsLocalChainPositionValid(
                   shape, dimension, position, dimensions, options, minimumOffset: minimumOffset);
    }

    private static bool SameDirection(VirtualDimension a, VirtualDimension b) {
        return a.Direction.DistanceTo(b.Direction) <= 1e-6;
    }

    private static bool HasWallSpan(VirtualDimension dimension, VirtualDimension wall, double tolerance) {
        return dimension.Anchors.Zip(dimension.Anchors.Skip(1), (a, b) =>
                Math.Abs(a.Coordinate - wall.Min) <= tolerance && Math.Abs(b.Coordinate - wall.Max) <= tolerance)
            .Any(matches => matches);
    }
}

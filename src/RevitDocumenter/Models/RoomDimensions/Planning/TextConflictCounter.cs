using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitDocumenter.Models.RoomDimensions.Geometry;
using RevitDocumenter.Models.RoomDimensions.Layout;

namespace RevitDocumenter.Models.RoomDimensions.Planning;

/// <summary>
/// Модель текста размеров (D62): прямоугольник текста каждого сегмента и его конфликты
/// с текстами, размерными и вспомогательными линиями других размеров помещения.
/// Count - подсчет в журнал планирования; FindConflict - проверка положения при раскладке (D65);
/// Place - сдвиг текстов, конфликт которых раскладка не устранила (D68).
/// </summary>
/// <remarks>
/// Ширина текста оценивается по числу знаков значения в мм: до создания размера Revit ее не дает.
/// Текст стоит по центру сегмента со стороны DimensionTextHelper.GetTextSide.
/// Для выносок толщин учитываются центры засечек. Продление вспомогательных линий за размерную не учитывается.
/// </remarks>
internal static class TextConflictCounter {
    public const string TextText = "текст/текст";
    public const string TextLine = "текст/размерная линия";
    public const string TextBeaconWall = "текст/маячковая перегородка";
    public const string TextWitness = "текст/вспомогательная линия";
    public const string WiderThanSegment = "текст шире сегмента";
    public const string TextDoor = "текст/дверное полотно";
    public const string TextDoorArc = "текст/дуга открывания";
    public const string TextWindowSwing = "текст/оконная створка";

    public const string ShiftAlong = "вдоль сегмента";
    public const string ShiftOtherSide = "на другую сторону линии";
    public const string ShiftOutside = "за сегмент";
    public const string ShiftOutsideOtherSide = "за сегмент на другую сторону линии";
    public const string ShiftLeader = "на выноске";
    public const string ShiftLeaderOtherSide = "на выноске на другой стороне линии";
    public const string ShiftStandard = "стандартное положение";

    // Запас от габарита оборудования компенсирует погрешность прямоугольной модели текста.
    private const double _equipmentClearanceRatio = 0.25;
    private const double _windowSwingClearanceRatio = 0.25;
    private const double _perpendicularTextGapRatio = 0.25;
    private const double _openingTextGapRatio = 0.75;
    private const double _leaderTextGapRatio = 0.4;
    private const double _leaderShelfGapRatio = 0.6;
    private const double _printOffsetLimitRatio = 2;
    private const double _wallTextGapRatio = 0.3;
    private static readonly double _minLocalOffset = UnitUtilsHelper.ConvertToInternalValue(150);
    private const double _inkOffsetRatio = 0.25;
    private const double _gridPrintGapRatio = 0.2;
    private const double _openingLineGapRatio = 0.5;

    // Шаг сдвига текста вдоль сегмента и запас у нового положения, доля высоты текста (50 мм при 1:100)
    private const double _shiftStepRatio = 0.25;
    // При переносе через линию штатная точка текста Revit может отличаться от расчётной.
    private const double _oppositeSideClearanceRatio = 0.5;
    // Зазор текста, вынесенного за сегмент, от вспомогательной линии, доля высоты текста
    private const double _outsideGapRatio = 0.5;
    // Оценка кандидатов сдвига (D71): цены видов сдвига - доли высоты текста (при 1:100 высота 200 мм)
    private const double _outsidePenaltyRatio = 0.5;
    private const double _leaderPenaltyRatio = 1.0;
    private const double _otherSidePenaltyRatio = 0.75;
    private const double _leaderCrossPenaltyRatio = 2.0;
    // Цена единицы длины выноски и недостающего зазора с соседями
    private const double _leaderLengthWeight = 0.5;
    private const double _nearnessWeight = 2.0;
    // Предпочтительный зазор от текста до чужой размерной линии, в долях высоты текста
    private const double _dimensionLineClearanceRatio = 1.15;
    // Дальние кандидаты за сегментом и на выноске: число шагов сдвига; уровни подъема выноски
    private const int _farSteps = 6;
    private const int _leaderLevels = 2;
    // Только для короткой подписи с неустранённым пересечением, до шести высот текста.
    private const int _extendedShiftSteps = 24;
    private const int _firstValueWithoutLeaderMm = 1000;
    private const int _wallThicknessLeaderSteps = 8;
    // При высоте текста 2,5 мм на листе диагональ выноски толщины не длиннее 8,125 мм.
    private const double _maxThicknessDiagonalRatio = 3.25;
    // Резервный предел длины диагонали выноски толщины (RT-057, только для резервного поиска).
    private const double _maxThicknessDiagonalFallbackRatio = 3.5;
    // Предел числа дополнительных кандидатов резервного поиска на одну выноску.
    private const int _fallbackMaxCandidates = 800;
    // У пересечения с чужой линией оставляем до центра засечки хотя бы половину высоты текста.
    private const double _tickClearanceRatio = 0.5;
    private const double _wallThicknessLineGapRatio = 0.2;
    private static readonly double[] _wallThicknessLeaderSlopes = [1, 0.75, 1.25];
    // Допуск касания текста линией, доля высоты текста (10 мм при 1:100), и проходы улучшения (D73)
    private const double _touchToleranceRatio = 0.05;
    private const int _improvementPasses = 3;
    // Отступ начала продолжения размерной линии от плоскости привязки при проверке контура, футы (1 мм)
    private const double _extensionStartOffset = 1.0 / 304.8;

    private const double _axisTolerance = 1e-9;

    public static void Count(List<VirtualDimension> dimensions, PlanningOptions options, List<string> log) {
        dimensions.ThrowIfNull();
        options.ThrowIfNull();
        log.ThrowIfNull();

        // Линия, лишь задевшая текст (допуск касания, D73), конфликтом не считается
        var texts = dimensions.SelectMany(d => GetTextBoxes(d, d.LinePosition, options, -GetTouchTolerance(options))).ToList();

        // Не конфликт, а признак мелкого сегмента, если текст не вынесен за сегмент (D3, D68)
        foreach(var text in texts.Where(t => t.Offset is null && t.Width > t.Value + options.CoordinateTolerance)) {
            text.Dimension.TextIssues.Add(WiderThanSegment);
            log.Add($"Текст {Describe(text)}: {WiderThanSegment} ({Mm(text.Width)} мм)");
        }

        // Пара текстов считается один раз и записывается за первым размером пары
        for(int i = 0; i < texts.Count; i++) {
            for(int j = i + 1; j < texts.Count; j++) {
                if(texts[i].Dimension != texts[j].Dimension && Intersects(texts[i].Corners, texts[j].Corners)) {
                    texts[i].Dimension.TextIssues.Add(TextText);
                    log.Add($"Конфликт {TextText}: {Describe(texts[i])} и {Describe(texts[j])}");
                }
            }
        }

        foreach(var text in texts) {
            string wallConflict = FindBeaconWallConflict(text, options);
            if(wallConflict != null) {
                text.Dimension.TextIssues.Add(TextBeaconWall);
                log.Add($"Конфликт {wallConflict}: {Describe(text)}");
            }
            var openingConflict = FindOpeningConflict(text, options);
            if(openingConflict != null) {
                text.Dimension.TextIssues.Add(openingConflict.Value.Kind);
                log.Add($"Конфликт {openingConflict.Value.Message}: {Describe(text)}");
            }
            foreach(var other in dimensions.Where(d => d != text.Dimension)) {
                if(Intersects(text.Corners, GetDimensionLine(other, other.LinePosition))) {
                    text.Dimension.TextIssues.Add(TextLine);
                    log.Add($"Конфликт {TextLine}: {Describe(text)} и линия размера {Names(other)}");
                }
                var witness = GetWitnessLines(other, other.LinePosition, options)
                    .FirstOrDefault(w => Intersects(text.Corners, w.Line));
                if(witness.Line != null) {
                    text.Dimension.TextIssues.Add(TextWitness);
                    log.Add($"Конфликт {TextWitness}: {Describe(text)} и вспомогательная линия размера "
                            + $"{Names(other)} у {witness.Element}");
                }
            }
        }
    }

    internal static void RefinePrintSpacing(RoomRunResult room) {
        var options = room.PlanningOptions;
        if(options is null || options.TextSize <= options.CoordinateTolerance) {
            return;
        }
        var dimensions = room.Dimensions;
        var shape = new ContourDimensionPlanner.RoomShape(room.Contour);
        var labels = dimensions.SelectMany(d => GetTextBoxes(d, d.LinePosition, options))
            .OrderBy(t => t.Leader is null)
            .ThenBy(t => t.Dimension.Kind == "Openings")
            .ToList();
        for(int i = 0; i < labels.Count; i++) {
            var text = labels[i];
            var others = labels.Where(t => t != text).ToList();
            var relocated = FindOpeningOffset(text, others, room, shape)
                            ?? FindClearanceOffset(text, others, dimensions, shape, options);
            if(relocated is null && (HasShelfLineConflict(text, dimensions, options)
                                     || others.Any(t => HasPrintConflict(text, t, options)))) {
                relocated = FindPrintOffset(text, others, dimensions, shape, options);
            }
            if(relocated != null) {
                var dimension = text.Dimension;
                dimension.TextOffsets[text.Segment] = relocated;
                labels[i] = GetTextBox(dimension, text.Segment, dimension.LinePosition, relocated, 0, options);
                room.PlanningLog.Add($"Просвет {Describe(text)}: сдвинут {relocated.Mode}, "
                                     + $"вдоль {Mm(relocated.Along)} мм, поперёк {Mm(relocated.Across)} мм");
            }
        }
        // Текст у двери мог уйти за сегмент уже после расстановки полок проёмов.
        RefineOpeningShelves(room, labels, shape);
        RefineDiagonal(room, labels, shape);
        RefineLeaderClearance(room, shape);
        RefineCrossingText(room, shape);
    }

    // Между поперечной цепочкой и одиночным размером стены может не хватать места для цифр.
    // Цепочку с выносками оставляем на месте. Только в последнюю очередь уменьшаем отступ от стены.
    private static void RefineCrossingText(RoomRunResult room, ContourDimensionPlanner.RoomShape shape) {
        var options = room.PlanningOptions;
        var dimensions = room.Dimensions;
        double step = options.TextSize * _shiftStepRatio;
        if(step <= options.CoordinateTolerance || options.Offset <= _minLocalOffset + options.CoordinateTolerance) {
            return;
        }
        var chains = dimensions.Where(d => d.Kind == "Chain" && !d.InvolvesInner && d.Status is null).ToList();
        foreach(var chain in chains) {
            var crossings = chains.Where(d => AreCrossingChains(chain, d)).ToList();
            if(crossings.Count == 0) {
                continue;
            }
            foreach(var text in GetTextBoxes(chain, chain.LinePosition, options, -GetTouchTolerance(options))) {
                if(text.Offset != null || text.Width >= text.Value
                   || !crossings.Any(d => Intersects(text.Corners, GetDimensionLine(d, d.LinePosition)))) {
                    continue;
                }
                var walls = dimensions.Where(d => d.Kind == "Contour" && !d.InvolvesInner && d.Status is null
                    && d.Anchors.Count == 2 && d.TextOffsets.Count == 0 && AreCrossingChains(chain, d)
                    && Math.Abs((d.LinePosition - d.ContourPosition) * d.SideSign - options.Offset)
                    <= options.CoordinateTolerance).ToList();
                if(walls.Count > 0) {
                    TryResolve(text, walls);
                }
            }
        }

        void TryResolve(TextBox text, List<VirtualDimension> walls) {
            var baseline = GetLayoutProblems(dimensions, shape.ContainsShape, options);
            if(TryShift(text, baseline)) {
                return;
            }
            double gap = options.Offset;
            while(gap > _minLocalOffset + options.CoordinateTolerance) {
                gap = Math.Max(_minLocalOffset, gap - step);
                foreach(var wall in walls) {
                    double target = wall.ContourPosition + wall.SideSign * gap;
                    if(!CanMoveWallDimension(wall, target, gap)) {
                        continue;
                    }
                    double start = wall.LinePosition;
                    wall.LinePosition = target;
                    if(TryShift(text, baseline)) {
                        room.PlanningLog.Add($"Просвет {Names(wall)}: локальный отступ от стены {Mm(gap)} мм");
                        return;
                    }
                    wall.LinePosition = start;
                }
            }
        }

        bool TryShift(TextBox text, HashSet<(VirtualDimension Dimension, int Segment)> baseline) {
            var chain = text.Dimension;
            var others = dimensions.SelectMany(d => GetTextBoxes(d, d.LinePosition, options))
                .Where(t => t.Dimension != chain || t.Segment != text.Segment).ToList();
            var offsets = GetTextOffsets(text, false, false, false, step / 2, options);
            foreach(var (offset, _) in offsets.TakeWhile(o => o.Offset.Mode == ShiftAlong)) {
                var placed = GetTextBox(chain, text.Segment, chain.LinePosition, offset, 0, options);
                if(!CanRelocateText(text, placed, others, dimensions, shape, options)) {
                    continue;
                }
                chain.TextOffsets[text.Segment] = offset;
                if(!GetLayoutProblems(dimensions, shape.ContainsShape, options).IsProperSubsetOf(baseline)) {
                    chain.TextOffsets.Remove(text.Segment);
                    continue;
                }
                room.PlanningLog.Add($"Пересечение {Describe(text)}: сдвиг вдоль на {Mm(offset.Along)} мм");
                return true;
            }
            return false;
        }

        bool CanMoveWallDimension(VirtualDimension wall, double target, double gap) {
            if(!ContourDimensionPlanner.IsLocalChainPositionValid(
                   shape, wall, target, dimensions, options, minimumOffset: gap)
               || ContourDimensionPlanner.MovesTextAcrossIgnoredWall(wall, target, options)
               || wall.Anchors.Any(a => a.WitnessLength(target) > options.MaxWitnessLine)
               || CountEquipmentOnLine(wall, target, options) > CountEquipmentOnLine(wall, wall.LinePosition, options)
               || FindConflict(wall, target, dimensions, options) != null) {
                return false;
            }
            var moved = GetTextBox(wall, 0, target, null, 0, options);
            if(moved is null) {
                return false;
            }
            var ink = GetInkBox(moved, options);
            var line = GetDimensionLine(wall, target);
            var others = dimensions.Where(d => d != wall)
                .SelectMany(d => GetTextBoxes(d, d.LinePosition, options)).ToList();
            return shape.ContainsShape(ink)
                   && !shape.Segments.Any(s => Distance(ink, [s.Start, s.End]) < options.TextSize * _wallTextGapRatio)
                   && !others.Any(t => t.Leader != null && (Intersects(line, t.Leader)
                       || Intersects(line, GetPrintedShelf(t))))
                   && CanRelocateText(moved, moved, others, dimensions, shape, options);
        }
    }

    // После выбора рядов толщин, но до создания цепочек при исключении общих размеров.
    // Ранний перенос подписи может присоединить цепочку к толщине и вернуть дубль общего размера.
    internal static void RefineChainEnds(RoomRunResult room) {
        var options = room.PlanningOptions;
        var dimensions = room.Dimensions;
        if(options is null || options.TextSize <= options.CoordinateTolerance
           || !dimensions.Any(d => d.Kind == "Chain" && d.Status is null)) {
            return;
        }
        var shape = new ContourDimensionPlanner.RoomShape(room.Contour);
        var labels = dimensions.SelectMany(d => GetTextBoxes(d, d.LinePosition, options)).ToList();
        for(int i = 0; i < labels.Count; i++) {
            var text = labels[i];
            var chain = text.Dimension;
            if(chain.Kind != "Chain" || chain.Status != null || text.Offset != null
               || text.Width <= text.Value + options.CoordinateTolerance
               || text.Segment != 0 && text.Segment != chain.Anchors.Count - 2
               || FindOpeningConflict(text, options) != null) {
                continue;
            }
            var others = labels.Where(t => t != text).ToList();
            var offset = FindEndLeader(text, others, dimensions, shape, options);
            if(offset != null) {
                chain.TextOffsets[text.Segment] = offset;
                labels[i] = GetTextBox(chain, text.Segment, chain.LinePosition, offset, 0, options);
                room.PlanningLog.Add($"Конец цепочки {Describe(text)}: {offset.Mode}, "
                                     + $"вдоль {Mm(offset.Along)} мм, поперёк {Mm(offset.Across)} мм");
            }
        }
    }

    internal static TextOffset FindOpeningEndLeader(
        VirtualDimension chain, int segment, List<VirtualDimension> layout,
        ContourDimensionPlanner.RoomShape shape, PlanningOptions options) {
        if(options.TextSize <= options.CoordinateTolerance || chain.Anchors.Count < 3
           || segment != 0 && segment != chain.Anchors.Count - 2
           || chain.TextOffsets.ContainsKey(segment)) {
            return null;
        }
        var text = GetTextBox(chain, segment, chain.LinePosition, null, 0, options);
        if(text is null || text.Width <= text.Value || FindOpeningConflict(text, options) != null) {
            return null;
        }
        var others = layout.SelectMany(d => GetTextBoxes(d, d.LinePosition, options))
            .Where(t => t.Dimension != chain || t.Segment != segment).ToList();
        return FindEndLeader(text, others, layout, shape, options);
    }

    // В узком углу полку у конца цепочки можно начать до засечки, не задевая следующий текст.
    private static TextOffset FindEndLeader(
        TextBox text, List<TextBox> others, List<VirtualDimension> dimensions,
        ContourDimensionPlanner.RoomShape shape, PlanningOptions options) {
        var chain = text.Dimension;
        double step = options.TextSize * _shiftStepRatio;
        // У простенка полка проходит над соседней подписью. Учитываем смещение цифр на печати.
        double inkOffset = chain.Kind == "Openings" ? options.TextSize * _inkOffsetRatio : 0;
        double lift = text.Sign * (options.TextSize + inkOffset + step);
        double limit = (text.Width + text.Value) / 2 + options.TextSize * _outsideGapRatio;
        // Между откосом и соседней линией проёма уточняем положение с шагом 0,05 высоты текста.
        double margin = chain.Kind == "Openings" ? step / 5 : step;
        foreach(double across in new[] { lift, GetOtherSideOffset(text, options) - lift }) {
            string mode = across == lift ? ShiftLeader : ShiftLeaderOtherSide;
            for(double along = limit - step; along > text.Width / 2 + margin; along -= margin) {
                var offset = new TextOffset(text.Segment == 0 ? along : -along, across, mode, true);
                var placed = GetTextBox(chain, text.Segment, chain.LinePosition, offset, margin, options);
                var ink = GetInkBox(placed, options);
                if(shape.ContainsShape(ink)
                   && (chain.Kind != "Openings" || !shape.Segments.Any(s =>
                       Distance(ink, [s.Start, s.End]) < options.TextSize * _wallTextGapRatio))
                   && CanRelocateText(text, placed, others, dimensions, shape, options)) {
                    return offset;
                }
            }
        }
        return null;
    }

    private static void RefineLeaderClearance(RoomRunResult room, ContourDimensionPlanner.RoomShape shape) {
        var options = room.PlanningOptions;
        var chains = room.Dimensions.Where(d => d.Kind is "Chain" or "Openings");
        foreach(var chain in chains) {
            foreach(var text in GetTextBoxes(chain, chain.LinePosition, options).Where(t => t.Leader != null)) {
                var ink = GetInkBox(text, options);
                var witness = room.Dimensions.FirstOrDefault(d => d != chain
                    && GetWitnessLines(d, d.LinePosition, options).Any(w => Near(ink, w.Line)));
                if(witness is null && !shape.Segments.Any(s => Near(ink, [s.Start, s.End]))) {
                    continue;
                }
                if(TryAdjust(text) || witness?.Kind != "Chain" || witness.InvolvesInner
                   || Math.Abs(witness.Direction.Dot(chain.Direction)) > _axisTolerance) {
                    continue;
                }
                // За полкой может не остаться места до текста поперечной цепочки.
                double start = witness.LinePosition;
                double target = start + witness.SideSign * options.TextSize;
                if(!ContourDimensionPlanner.IsLocalChainPositionValid(shape, witness, target, room.Dimensions, options)
                   || ContourDimensionPlanner.MovesTextAcrossIgnoredWall(witness, target, options)
                   || witness.Anchors.Any(a => a.WitnessLength(target) > options.MaxWitnessLine)) {
                    continue;
                }
                var baseline = GetLayoutProblems(room.Dimensions, shape.ContainsShape, options);
                witness.LinePosition = target;
                if(!GetLayoutProblems(room.Dimensions, shape.ContainsShape, options).IsSubsetOf(baseline)
                   || !TryAdjust(text)) {
                    witness.LinePosition = start;
                } else {
                    room.PlanningLog.Add($"Просвет у выноски: перенос {Names(witness)} на {Mm(target - start)} мм");
                }
            }
        }

        bool Near(List<Point2D> ink, List<Point2D> edge) {
            return Distance(ink, edge) < options.TextSize * _wallTextGapRatio;
        }

        bool TryAdjust(TextBox text) {
            var dimension = text.Dimension;
            var baseline = GetLayoutProblems(room.Dimensions, shape.ContainsShape, options);
            var others = room.Dimensions.SelectMany(d => GetTextBoxes(d, d.LinePosition, options))
                .Where(t => t.Dimension != dimension || t.Segment != text.Segment).ToList();
            var lines = room.Dimensions.SelectMany(d => GetWitnessLines(d, d.LinePosition, options).Select(w => w.Line))
                .Concat(shape.Segments.Select(s => new List<Point2D> { s.Start, s.End })).ToList();
            double step = options.TextSize * _shiftStepRatio;
            for(int i = 1; i <= 4; i++) {
                double across = text.Offset.Across - text.Sign * i * step / 2;
                foreach(int k in new[] { 0, -1, 1, -2, 2, -3, 3 }) {
                    var offset = new TextOffset(text.Offset.Along + k * step, across, text.Offset.Mode, true);
                    var placed = GetTextBox(dimension, text.Segment, dimension.LinePosition, offset, 0, options);
                    var ink = GetInkBox(placed, options);
                    if(!shape.ContainsShape(ink) || lines.Any(line => Near(ink, line))
                       || !CanRelocateText(text, placed, others, room.Dimensions, shape, options)) {
                        continue;
                    }
                    dimension.TextOffsets[text.Segment] = offset;
                    if(!GetLayoutProblems(room.Dimensions, shape.ContainsShape, options).IsSubsetOf(baseline)) {
                        dimension.TextOffsets[text.Segment] = text.Offset;
                        continue;
                    }
                    room.PlanningLog.Add($"Просвет {Describe(text)}: полка на {Mm(across)} мм от линии");
                    return true;
                }
            }
            return false;
        }
    }

    private static TextOffset FindOpeningOffset(
        TextBox text, List<TextBox> others, RoomRunResult room, ContourDimensionPlanner.RoomShape shape) {
        var chain = text.Dimension;
        var options = room.PlanningOptions;
        if(chain.Kind != "Openings" || text.Offset is null) {
            return null;
        }
        // После выравнивания ярусов у полотна может освободиться место ближе к центру проёма.
        double tickGap = (text.Value - text.Width) / 2 - Math.Abs(text.Offset.Along);
        if(text.Offset.Mode == ShiftAlong && tickGap < options.TextSize / 2) {
            // Для одиночной ширины у засечки сохраняем зазор до полотна без запаса на шаг поиска.
            bool withMargin = chain.Anchors.Count > 2 || tickGap >= options.TextSize * _shiftStepRatio;
            foreach(var offset in GetAlongOffsets(chain, text.Segment, options)) {
                if(Math.Abs(offset.Along) >= Math.Abs(text.Offset.Along) - options.CoordinateTolerance) {
                    break;
                }
                if(offset.Along * text.Offset.Along >= 0
                   && CanPlaceAlong(chain, text.Segment, offset, room, shape, withMargin)) {
                    var placed = GetTextBox(chain, text.Segment, chain.LinePosition, offset, 0, options);
                    if(!others.Any(other => HasPrintConflict(placed, other, options))) {
                        return offset;
                    }
                }
            }
        }
        if(text.Leader is null || text.Offset.Across * text.Sign <= 0 || !HitsAdjacentText(text)) {
            return null;
        }
        // Поднимаем полку над видимыми цифрами, пока остаётся место до следующего яруса.
        for(int i = 1; i <= 8; i++) {
            double across = text.Offset.Across + text.Sign * i * options.TextSize / 8;
            var offset = new TextOffset(text.Offset.Along, across, text.Offset.Mode, true);
            var placed = GetTextBox(chain, text.Segment, chain.LinePosition, offset, 0, options);
            if(!HitsAdjacentText(placed) && shape.ContainsShape(GetInkBox(placed, options))
               && CanRelocateText(text, placed, others, room.Dimensions, shape, options)) {
                return offset;
            }
        }
        return null;

        bool HitsAdjacentText(TextBox label) {
            var shelf = GetPrintedShelf(label);
            return others.Any(t => t.Dimension == chain && Math.Abs(t.Segment - label.Segment) == 1
                && Distance(shelf, GetInkBox(t, options)) < options.TextSize * _leaderTextGapRatio);
        }
    }

    // Revit проводит полку на уровне смещения текста, без зазора между полкой и цифрами.
    private static List<Point2D> GetPrintedShelf(TextBox text) {
        var dimension = text.Dimension;
        double level = dimension.LinePosition + text.Offset.Across;
        var delta = dimension.Perpendicular * (level - text.Leader[1].Dot(dimension.Perpendicular));
        return GetLeaderShelf(text).Select(p => p + delta).ToList();
    }

    // При поперечном сдвиге за конец размера Revit проводит диагональ до уровня полки.
    // Если она прошла через параллельную подпись, укорачиваем вынос и сдвигаем соседа вдоль сегмента.
    private static void RefineDiagonal(
        RoomRunResult room, List<TextBox> labels, ContourDimensionPlanner.RoomShape shape) {
        var options = room.PlanningOptions;
        foreach(var text in labels.Where(t => t.Dimension.Kind == "Contour" && t.Dimension.Anchors.Count == 2
                    && t.Offset?.Mode == ShiftOutsideOtherSide && t.Width > t.Value)) {
            var dimension = text.Dimension;
            var others = labels.Where(t => t != text).ToList();
            var diagonal = Diagonal(text.Offset.Along);
            var neighbor = others.FirstOrDefault(t => t.Dimension.Kind == "Contour" && t.Dimension.Anchors.Count == 2
                && t.Offset is null && t.Width <= t.Value && !t.Dimension.InvolvesInner
                && Math.Abs(t.Dimension.Direction.Cross(dimension.Direction)) < _axisTolerance
                && Intersects(diagonal, GetInkBox(t, options)));
            if(neighbor is null) {
                continue;
            }

            var other = neighbor.Dimension;
            double step = options.TextSize * _shiftStepRatio;
            double minimum = (text.Value + text.Width) / 2 + options.TextSize * _outsideGapRatio;
            for(double distance = Math.Abs(text.Offset.Along) - step; distance >= minimum; distance -= step) {
                double along = Math.Sign(text.Offset.Along) * distance;
                var offset = new TextOffset(along, text.Offset.Across, text.Offset.Mode);
                var placed = GetTextBox(dimension, 0, dimension.LinePosition, offset, step, options);
                if(!shape.ContainsShape(GetInkBox(placed, options))
                   || !ExtensionFitsRoom(text, offset, shape.ContainsShape)
                   || GetEquipmentConflict(placed, options, adjustInk: true) != null) {
                    continue;
                }
                var line = Diagonal(along);
                if(!shape.ContainsShape(line)
                   || others.Any(t => t != neighbor && Intersects(line, GetInkBox(t, options)))) {
                    continue;
                }
                dimension.TextOffsets[0] = offset;
                foreach(var shift in GetAlongOffsets(other, 0, options)) {
                    if(!CanPlaceAlong(other, 0, shift, room, shape)) {
                        continue;
                    }
                    var moved = GetTextBox(other, 0, other.LinePosition, shift, 0, options);
                    if(Intersects(line, GetInkBox(moved, options)) || !shape.ContainsShape(GetInkBox(moved, options))) {
                        continue;
                    }
                    other.TextOffsets[0] = shift;
                    if(FindCandidateConflict(placed, room.Dimensions, shape.ContainsShape, options) is null) {
                        room.PlanningLog.Add($"Диагональ {Describe(text)}: вдоль {Mm(along)} мм, "
                                             + $"{Describe(neighbor)} вдоль {Mm(shift.Along)} мм");
                        return;
                    }
                    other.TextOffsets.Remove(0);
                }
                dimension.TextOffsets[0] = text.Offset;
            }

            Point2D[] Diagonal(double along) {
                double center = (dimension.Min + dimension.Max) / 2;
                return [
                    ToWorld(dimension, center, dimension.LinePosition),
                    ToWorld(dimension, center + along - Math.Sign(along) * text.Width / 2,
                        dimension.LinePosition + text.Offset.Across)
                ];
            }
        }
    }

    private static void RefineOpeningShelves(
        RoomRunResult room, List<TextBox> labels, ContourDimensionPlanner.RoomShape shape) {
        var options = room.PlanningOptions;
        var ends = labels.Where(t => t.Offset?.Mode == ShiftOutside).ToList();
        if(ends.Count == 0) {
            return;
        }
        for(int i = 0; i < labels.Count; i++) {
            var text = labels[i];
            var chain = text.Dimension;
            if(chain.Kind != "Openings" || text.Leader is null || text.Offset.Across * text.Sign >= 0
               || !NearEnd(text)) {
                continue;
            }
            var others = labels.Where(t => t != text).ToList();
            for(int k = 1; k <= 4; k++) {
                double shift = text.Sign * k * options.TextSize / 8;
                var offset = new TextOffset(text.Offset.Along, text.Offset.Across + shift, text.Offset.Mode, true);
                var placed = GetTextBox(chain, text.Segment, chain.LinePosition, offset, 0, options);
                if(NearEnd(placed) || !CanRelocateText(text, placed, others, room.Dimensions, shape, options)) {
                    continue;
                }
                chain.TextOffsets[text.Segment] = offset;
                labels[i] = placed;
                room.PlanningLog.Add($"Просвет {Describe(text)}: сдвиг полки поперёк на {Mm(shift)} мм");
                break;
            }
        }

        bool NearEnd(TextBox label) {
            // На обратной стороне Revit рисует полку под цифрами, дальше от линии, чем ближний угол текста.
            var dimension = label.Dimension;
            var shelf = GetPrintedShelf(label);
            return ends.Any(t => Math.Abs(t.Dimension.Direction.Dot(dimension.Direction)) < _axisTolerance
                && Distance(shelf, GetInkBox(t, options)) < options.TextSize * _leaderTextGapRatio);
        }
    }

    /// <summary>
    /// После исключения общих размеров у конфликтующей подписи могло освободиться место на её сегменте.
    /// Линии и выноски остаются на месте. Для построенной цепочки сначала подтверждаем сдвиг в Revit.
    /// </summary>
    internal static void RefineChainText(RoomRunResult room, Func<VirtualDimension, int, double, bool> tryShift) {
        var options = room.PlanningOptions;
        if(options is null || options.TextSize * _shiftStepRatio <= options.CoordinateTolerance) {
            return;
        }
        var shape = new ContourDimensionPlanner.RoomShape(room.Contour);
        var chains = room.Dimensions.Where(d => d.Kind == "Chain" && !d.InvolvesInner
            && !d.WallThicknessSegment.HasValue && (d.Status is null or "Ok") && d.TextIssues.Count == 0);
        foreach(var chain in chains) {
            foreach(var text in GetTextBoxes(chain, chain.LinePosition, options, -GetTouchTolerance(options))) {
                if(text.Offset is not (null or { Mode: ShiftAlong, Across: 0, Leader: false })
                   || !HasLayoutProblem(text, room.Dimensions, shape.ContainsShape, options)) {
                    continue;
                }
                int segment = text.Segment;
                var offset = FindChainTextOffset(text, room, shape);
                if(offset is null) {
                    continue;
                }
                double shift = offset.Along - (text.Offset?.Along ?? 0);
                if(chain.Status == "Ok" && !tryShift(chain, segment, shift)) {
                    room.PlanningLog.Add($"После пропуска общего размера: Revit отклонил сдвиг {Describe(text)}");
                    continue;
                }
                chain.TextOffsets[segment] = offset;
                room.PlanningLog.Add($"После пропуска общего размера: {Describe(text)}, сдвиг вдоль на {Mm(shift)} мм");
            }
        }
    }

    // Пробуем более низкий уровень той же выноски до создания цепочки. При успехе общий
    // размер будет исключён, поэтому его линию и подпись в этой пробе не учитываем.
    internal static void ShortenOpeningLeaders(
        RoomRunResult room, VirtualDimension chain, VirtualDimension total) {
        var options = room.PlanningOptions;
        if(!chain.TextOffsets.Values.Any(o => o.Leader) || options.TextSize <= options.CoordinateTolerance) {
            return;
        }
        var shape = new ContourDimensionPlanner.RoomShape(room.Contour);
        var dimensions = room.Dimensions.Where(d => d != total).ToList();
        double step = options.TextSize * _shiftStepRatio;
        foreach(var text in GetTextBoxes(chain, chain.LinePosition, options).Where(t => t.Leader != null)) {
            var others = dimensions.SelectMany(d => GetTextBoxes(d, d.LinePosition, options))
                .Where(t => t.Dimension != chain || t.Segment != text.Segment).ToList();
            var offsets = GetTextOffsets(text, text.Width > text.Value + options.CoordinateTolerance,
                text.Segment == 0, text.Segment == chain.Anchors.Count - 2, step, options);
            foreach(var (offset, _) in offsets) {
                if(!offset.Leader || Math.Abs(offset.Along - text.Offset.Along) > options.CoordinateTolerance
                   || Math.Sign(offset.Across) != Math.Sign(text.Offset.Across)
                   || Math.Abs(offset.Across) >= Math.Abs(text.Offset.Across) - options.CoordinateTolerance) {
                    continue;
                }
                var placed = GetTextBox(chain, text.Segment, chain.LinePosition, offset, 0, options);
                if(CanRelocateText(text, placed, others, dimensions, shape, options)) {
                    room.PlanningLog.Add($"Проба без общего размера: {Describe(text)}, "
                                         + $"выноска поперёк {Mm(offset.Across)} мм");
                    chain.TextOffsets[text.Segment] = offset;
                    break;
                }
            }
        }
    }

    internal static TextOffset MoveLeaderAlong(
        VirtualDimension chain, int segment, RoomRunResult room, ContourDimensionPlanner.RoomShape shape) {
        var options = room.PlanningOptions;
        var offset = chain.TextOffsets[segment];
        var original = GetTextBox(chain, segment, chain.LinePosition, offset, 0, options);
        var others = room.Dimensions.SelectMany(d => GetTextBoxes(d, d.LinePosition, options))
            .Where(t => t.Dimension != chain || t.Segment != segment).ToList();
        double step = options.TextSize * _shiftStepRatio;
        for(int i = 1; i <= 4; i++) {
            double along = offset.Along + Math.Sign(offset.Along) * i * step;
            var moved = new TextOffset(along, offset.Across, offset.Mode, true);
            var text = GetTextBox(chain, segment, chain.LinePosition, moved, step, options);
            if(CanRelocateText(original, text, others, room.Dimensions, shape, options)) {
                return moved;
            }
        }
        return null;
    }

    private static bool CanRelocateText(
        TextBox original, TextBox placed, List<TextBox> others, IReadOnlyList<VirtualDimension> dimensions,
        ContourDimensionPlanner.RoomShape shape, PlanningOptions options) {
        return FindCandidateConflict(placed, dimensions, shape.ContainsShape, options) is null
               && !others.Any(other => HasPrintConflict(placed, other, options))
               && !HasShelfLineConflict(placed, dimensions, options)
               && GetEquipmentConflict(placed, options) is null
               && !CrossesGrid(placed, options.GridLines, options, options.TextSize * _gridPrintGapRatio)
               && (placed.Leader is null || !LeaderCrossesLines(placed, dimensions, options)
                   || original.Leader != null && LeaderCrossesLines(original, dimensions, options));
    }

    internal static void TryPlaceDoorLeader(
        VirtualDimension dimension, RoomRunResult room, ContourDimensionPlanner.RoomShape shape) {
        var options = room.PlanningOptions;
        var text = GetTextBox(dimension, 0, dimension.LinePosition, null, 0, options);
        if(text is null || Math.Round(UnitUtilsHelper.ConvertFromInternalValue(text.Value)) >= _firstValueWithoutLeaderMm) {
            return;
        }
        var others = room.Dimensions.Where(d => d != dimension)
            .SelectMany(d => GetTextBoxes(d, d.LinePosition, options)).ToList();
        double step = options.TextSize * _shiftStepRatio;
        double start = (text.Value + text.Width) / 2 + options.TextSize * _outsideGapRatio;
        // Выноска остаётся со стороны текста, чтобы не пересекать полотно у исходной отметки.
        for(int i = 0; i <= _farSteps + 2; i++) {
            foreach(int sign in new[] { -1, 1 }) {
                double along = sign * (start + i * step);
                for(int k = 2; k <= 6; k++) {
                    var offset = new TextOffset(along, text.Sign * k * step, ShiftLeader, true);
                    var placed = GetTextBox(dimension, 0, dimension.LinePosition, offset, step, options);
                    if(FindCandidateConflict(placed, room.Dimensions, shape.ContainsShape, options) != null
                       || !shape.ContainsShape(GetInkBox(placed, options)) || GetEquipmentConflict(placed, options) != null
                       || HasShelfLineConflict(placed, room.Dimensions, options)
                       || CrossesGrid(placed, options.GridLines, options, options.TextSize * _gridPrintGapRatio)) {
                        continue;
                    }
                    var shelf = GetPrintedShelf(placed);
                    Point2D[] line = [placed.Leader[0], shelf[0]];
                    if(!shape.ContainsShape(line) || !shape.ContainsShape(shelf)
                       || options.DoorLeaves.Any(leaf => Intersects(line, leaf.Corners))
                       || options.DoorOpeningArcs.Any(arc =>
                           DistanceToDoorArc(line, arc, options.CoordinateTolerance) <= options.CoordinateTolerance)
                       || others.Any(t => Intersects(line, GetInkBox(t, options)) || HasPrintConflict(placed, t, options))) {
                        continue;
                    }
                    dimension.TextOffsets[0] = offset;
                    room.PlanningLog.Add($"У двери {Describe(text)}: выноска вдоль {Mm(along)} мм, "
                                         + $"поперёк {Mm(offset.Across)} мм");
                    return;
                }
            }
        }
    }

    internal static bool ReturnTextToSegment(
        VirtualDimension chain, RoomRunResult room, ContourDimensionPlanner.RoomShape shape) {
        bool changed = false;
        foreach(var text in GetTextBoxes(chain, chain.LinePosition, room.PlanningOptions)) {
            if(text.Offset?.Mode == ShiftOtherSide && FindChainTextOffset(text, room, shape) is { } offset) {
                chain.TextOffsets[text.Segment] = offset;
                changed = true;
            }
        }
        return changed;
    }

    private static TextOffset FindChainTextOffset(
        TextBox text, RoomRunResult room, ContourDimensionPlanner.RoomShape shape) {
        var options = room.PlanningOptions;
        var chain = text.Dimension;
        int segment = text.Segment;
        var others = room.Dimensions.SelectMany(d => GetTextBoxes(d, d.LinePosition, options))
            .Where(t => t.Dimension != chain || t.Segment != segment).ToList();
        return GetAlongOffsets(chain, segment, options)
            .Where(candidate => CanPlaceAlong(chain, segment, candidate, room, shape))
            .Select(candidate => GetTextBox(chain, segment, chain.LinePosition, candidate, 0, options))
            .Where(placed => !others.Any(other => HasPrintConflict(placed, other, options)))
            .OrderBy(placed => GetTextOffsetPriority(text, options, wider: false, placed.Offset,
                crosses: false, keepTextSide: false, towardPivot: 0))
            .ThenBy(placed => Math.Abs(placed.Offset.Along)
                              + GetNearnessPenalty(placed, room.Dimensions, shape.Segments, options))
            .FirstOrDefault()?.Offset;
    }

    internal static TextOffset FindAlongPrintOffset(
        VirtualDimension dimension, int segment, IReadOnlyList<VirtualDimension> dimensions,
        ContourDimensionPlanner.RoomShape shape, PlanningOptions options) {
        dimension.TextOffsets.TryGetValue(segment, out var currentOffset);
        var text = GetTextBox(dimension, segment, dimension.LinePosition, currentOffset, 0, options);
        if(text is null || text.Leader != null || text.Width > text.Value + options.CoordinateTolerance) {
            return null;
        }
        var others = dimensions.SelectMany(d => GetTextBoxes(d, d.LinePosition, options))
            .Where(other => other.Dimension != dimension || other.Segment != segment).ToList();
        return FindPrintOffset(text, others, dimensions, shape, options);
    }

    // У засечки соседнего проёма меняем только выноску короткого сегмента, сохраняя оба ряда.
    private static TextOffset FindOpeningTickClearance(
        TextBox text, List<TextBox> others, List<VirtualDimension> dimensions,
        ContourDimensionPlanner.RoomShape shape, PlanningOptions options) {
        var chain = text.Dimension;
        var ticks = dimensions.Where(d => d.Kind == "Openings"
                && Math.Abs(d.Direction.Cross(chain.Direction)) < _axisTolerance)
            .SelectMany(d => d.Anchors.Select(a => ToWorld(d, a.Coordinate, d.LinePosition))).ToList();
        double step = options.TextSize * _shiftStepRatio;
        double gap = options.TextSize * _tickClearanceRatio + step / 2;
        if(!ticks.Any(t => PointSegmentDistance(t, text.Leader[0], text.Leader[1]) < gap)) {
            return null;
        }
        var original = text.Offset;
        var lines = dimensions.Where(d => d != chain).SelectMany(d =>
            GetWitnessLines(d, d.LinePosition, options).Select(w => w.Line)
                .Append(GetDimensionLine(d, d.LinePosition))).ToList();
        // Приближаем изгиб к уровню середины сегмента. Если цифры задевают засечку, отодвигаем полку.
        for(int i = 0; i <= 4; i++) {
            double across = original.Across + Math.Sign(original.Across) * i * step;
            for(double along = text.Width / 2 + step / 2; along < Math.Abs(original.Along); along += step / 2) {
                var offset = new TextOffset(Math.Sign(original.Along) * along, across, original.Mode, true);
                var placed = GetTextBox(chain, text.Segment, chain.LinePosition, offset, 0, options);
                var shelf = GetPrintedShelf(placed);
                var ink = GetInkBox(placed, options);
                if(ticks.Any(t => PointSegmentDistance(t, placed.Leader[0], placed.Leader[1]) < gap
                       || PointSegmentDistance(t, shelf[0], shelf[1]) < gap || Distance(ink, [t]) < gap)
                   || !shape.ContainsShape(ink) || !shape.ContainsShape(shelf)
                   || lines.Any(line => Intersects(ink, line))
                   || !IsLeaderPathClear(placed.Leader, shelf, lines, options, options.CoordinateTolerance)
                   || !CanRelocateText(text, placed, others, dimensions, shape, options)) {
                    continue;
                }
                return offset;
            }
        }
        return null;
    }

    // После расстановки проёмов видны и пересекающие полку линии, и свободные концы коротких размеров.
    private static TextOffset FindClearanceOffset(
        TextBox text, List<TextBox> others, List<VirtualDimension> dimensions,
        ContourDimensionPlanner.RoomShape shape, PlanningOptions options) {
        var dimension = text.Dimension;
        double step = options.TextSize * _shiftStepRatio;
        if(text.Leader != null && dimension.Kind == "Chain" && text.Width > text.Value
           && !dimension.WallThicknessSegment.HasValue && step > options.CoordinateTolerance) {
            return FindOpeningTickClearance(text, others, dimensions, shape, options);
        }
        if(text.Leader != null && dimension.Kind == "Openings" && text.Width > text.Value
           && text.Offset.Across * text.Sign > 0 && LeaderCrossesLines(text, dimensions, options)) {
            // В тесном углу полка может начинаться у середины сегмента, ещё до выносной линии.
            for(double along = text.Width / 2; along < Math.Abs(text.Offset.Along); along += step) {
                var offset = new TextOffset(Math.Sign(text.Offset.Along) * along,
                    text.Sign * options.TextSize, ShiftLeader, true);
                var placed = GetTextBox(dimension, text.Segment, dimension.LinePosition, offset, 0, options);
                if(!LeaderCrossesLines(placed, dimensions, options) && !NearLine(placed)
                   && CanRelocateText(text, placed, others, dimensions, shape, options)) {
                    return offset;
                }
            }
        }
        if(dimension.Kind != "Contour" || text.Leader != null || text.Width > text.Value
           || dimension.Anchors.Count != 2) {
            return null;
        }
        bool door = HasDoorConflict(dimension, options);
        if(!door && !NearLine(text)) {
            return null;
        }
        foreach(var (offset, _) in GetTextOffsets(text, false, true, true, step, options)) {
            if(offset.Mode != ShiftAlong && !(door && offset.Mode == ShiftOutside)) {
                continue;
            }
            var placed = GetTextBox(dimension, text.Segment, dimension.LinePosition, offset, 0, options);
            if(!NearLine(placed) && ExtensionFitsRoom(text, offset, shape.ContainsShape)
               && CanRelocateText(text, placed, others, dimensions, shape, options)) {
                return offset;
            }
        }
        return null;

        bool NearLine(TextBox label) {
            var ink = GetInkBox(label, options);
            return dimensions.Any(d => Math.Abs(d.Direction.Dot(dimension.Direction)) < _axisTolerance
                && Distance(ink, GetDimensionLine(d, d.LinePosition)) < options.TextSize * _wallTextGapRatio);
        }
    }

    private static TextOffset FindPrintOffset(
        TextBox text, IReadOnlyList<TextBox> others, IReadOnlyList<VirtualDimension> dimensions,
        ContourDimensionPlanner.RoomShape shape, PlanningOptions options) {
        var dimension = text.Dimension;
        double step = options.TextSize * _shiftStepRatio;
        bool wider = text.Width > text.Value + options.CoordinateTolerance;
        var originalEquipment = GetEquipmentConflict(text, options);
        var offsets = GetTextOffsets(text, wider, text.Segment == 0, text.Segment == dimension.Anchors.Count - 2,
            step, options).Select(candidate => candidate.Offset);
        if(HasShelfLineConflict(text, dimensions, options)) {
            var leader = text.Offset;
            // Локально меняем высоту полки, сохраняя подходящее положение текста вдоль сегмента.
            offsets = offsets.Concat(new[] { -2, -1, 1, 2 }.Select(k =>
                new TextOffset(leader.Along, leader.Across + k * step, leader.Mode, true)));
        }
        TextOffset best = null;
        double bestCost = options.TextSize * _printOffsetLimitRatio + _axisTolerance;
        foreach(var offset in offsets) {
            if(!wider && text.Leader is null && offset.Mode != ShiftAlong) {
                continue;
            }
            var candidate = GetTextBox(dimension, text.Segment, dimension.LinePosition, offset, 0, options);
            double cost = Math.Abs(offset.Along - (text.Offset?.Along ?? 0))
                          + Math.Abs(offset.Across - (text.Offset?.Across ?? 0));
            if(cost >= bestCost || others.Any(other => HasPrintConflict(candidate, other, options))
               || HasShelfLineConflict(candidate, dimensions, options)
               || FindCandidateConflict(candidate, dimensions, shape.ContainsShape, options) != null
               || !ExtensionFitsRoom(text, offset, shape.ContainsShape)
               || GetEquipmentConflict(candidate, options) is ElementId hit && hit != originalEquipment) {
                continue;
            }
            best = offset;
            bestCost = cost;
        }
        return best;
    }

    private static bool HasPrintConflict(TextBox a, TextBox b, PlanningOptions options) {
        double leaderGap = options.TextSize * _leaderTextGapRatio;
        if((a.Leader != null && Distance(GetLeaderShelf(a), b.Corners) < leaderGap)
           || (b.Leader != null && Distance(GetLeaderShelf(b), a.Corners) < leaderGap)) {
            return true;
        }
        if(a.Leader != null && b.Leader != null
           && (Intersects(a.Leader, b.Leader) || Intersects(a.Leader, GetLeaderShelf(b))
               || Intersects(GetLeaderShelf(a), b.Leader) || Intersects(GetLeaderShelf(a), GetLeaderShelf(b)))) {
            return true;
        }
        if(a.Dimension == b.Dimension) {
            return false;
        }
        double dot = Math.Abs(a.Dimension.Direction.Dot(b.Dimension.Direction));
        if(dot < _axisTolerance) {
            return Distance(a.Corners, b.Corners) < options.TextSize * _perpendicularTextGapRatio;
        }
        bool adjacentOpeningTier = (a.Dimension.Kind == "Openings") != (b.Dimension.Kind == "Openings");
        return adjacentOpeningTier && dot > 1 - _axisTolerance
               && Distance(a.Corners, b.Corners) < options.TextSize * _openingTextGapRatio;
    }

    private static List<Point2D> GetLeaderShelf(TextBox text) {
        var corner = text.Leader[1];
        return [corner, corner + text.Dimension.Direction * (text.Width * Math.Sign(text.Offset.Along))];
    }

    // После удаления дублей в соседнем помещении у полки толщины может появиться свободное место.
    internal static void RefineWallThicknessLeaders(
        IReadOnlyList<RoomRunResult> rooms, Func<VirtualDimension, int, double, bool> tryShift) {
        var neighbors = rooms.SelectMany(r => r.Dimensions.Select(d => (Dimension: d, r.PlanningOptions)))
            .ToDictionary(item => item.Dimension, item => item.PlanningOptions);
        var shapes = rooms.ToDictionary(r => r, r => new ContourDimensionPlanner.RoomShape(r.Contour));
        foreach(var pair in neighbors) {
            var dimension = pair.Key;
            var options = pair.Value;
            if(dimension.WallThicknessSegment is not int segment || dimension.Anchors.Count == 2
               || !dimension.TextOffsets.TryGetValue(segment, out var offset) || !offset.Leader) {
                continue;
            }
            var text = GetTextBox(dimension, segment, dimension.LinePosition, offset, 0, options);
            if(text is null) {
                continue;
            }
            var ink = GetInkBox(text, options);
            if(!neighbors.Keys.Any(d => d != dimension
                    && Math.Abs(d.Direction.Cross(dimension.Direction)) <= _axisTolerance
                    && Distance(ink, GetDimensionLine(d, d.LinePosition)) < options.TextSize * _wallTextGapRatio)) {
                continue;
            }
            var side = rooms.FirstOrDefault(r => shapes[r].ContainsShape(ink));
            if(side is null) {
                continue;
            }
            var result = FindWallThicknessTextPlacement(dimension, Math.Sign(offset.Along), shapes[side],
                options, neighbors, side.PlanningOptions, out _, offset);
            if(result is { } placed && !placed.Residual && placed.Offset != offset
               && TryWithBendCheck(dimension, placed.Offset, shapes[side], options,
                   dimension.AcceptedThicknessPlacement?.Fallback?.Level == 2,
                   () => tryShift(dimension, segment, placed.Offset.Across - offset.Across))) {
                dimension.TextOffsets[segment] = placed.Offset;
                placed.Fallback = dimension.AcceptedThicknessPlacement?.Fallback;
                var owner = rooms.First(r => r.Dimensions.Contains(dimension));
                WallThicknessPlanner.RecordPlacement(owner, dimension, placed, side);
                side.PlanningLog.Add($"Просвет {Describe(text)}: полка поперёк {Mm(placed.Offset.Across)} мм");
            } else if(result is { Residual: true }) {
                side.PlanningLog.Add($"Остаточный конфликт выноски толщины: {Describe(text)}");
            }
        }
    }

    internal sealed class ThicknessPlacement {
        public ThicknessPlacement(TextOffset offset, bool crossesLines, double cost,
            bool crossesArc = false, bool aligned = false, bool residual = false, bool tight = false,
            ThicknessFallback fallback = null, bool crossesWalls = false, bool shelfObstacle = false,
            bool standard = false, string standardReason = null) {
            Offset = offset;
            CrossesLines = crossesLines;
            Cost = cost;
            CrossesArc = crossesArc;
            Aligned = aligned;
            Residual = residual;
            Tight = tight;
            Fallback = fallback;
            CrossesWalls = crossesWalls;
            ShelfObstacle = shelfObstacle;
            Standard = standard;
            StandardReason = standardReason;
        }

        public TextOffset Offset { get; }
        public bool CrossesLines { get; }
        public double Cost { get; }
        public bool CrossesArc { get; set; }
        public bool Aligned { get; }
        // Жёстко недопустимая геометрия: полка вне помещения/пересекает стену либо неверный вынос.
        public bool Residual { get; }
        // Геометрия допустима, но визуальный просвет меньше предпочтительного.
        public bool Tight { get; }
        // Диагностика резервного поиска; null, если стандартный алгоритм дал допустимое положение.
        public ThicknessFallback Fallback { get; set; }
        public int LogIndex { get; set; }
        public double Diagonal { get; set; }
        public double Clearance { get; set; }
        public double ShelfClearance { get; set; }
        public bool ShelfValid { get; set; }
        public bool ReentersWall { get; set; }
        public bool CrossesWalls { get; set; }
        // Полка пересекает сантехнику или полотно двери (нежелательно, но допустимо).
        public bool ShelfObstacle { get; set; }
        // Возврат текста толщины в стандартное положение без выноски.
        public bool Standard { get; }
        public string StandardReason { get; }
    }

    // Диагностика резервного поиска положения выноски толщины (RT-057).
    internal sealed class ThicknessFallback {
        public string Reason { get; set; }
        public int Level { get; set; }
        public int Candidates { get; set; }
        public int CheckedLevel1 { get; set; }
        public int CheckedLevel2 { get; set; }
        public string RejectedLevel1 { get; set; }
        public string RejectedLevel2 { get; set; }
        public double Diagonal { get; set; }
        public double Clearance { get; set; }
        public double Along { get; set; }
        public double Across { get; set; }
        public bool AfterShelfValid { get; set; }
    }

    private sealed class ThicknessLeaderGeometry {
        public ThicknessLeaderGeometry(bool admissible, bool preferred, double clearance, string issue,
            bool crossesWalls = false, bool reentersWall = false, double shelfClearance = double.MaxValue) {
            Admissible = admissible;
            Preferred = preferred;
            Clearance = clearance;
            Issue = issue;
            CrossesWalls = crossesWalls;
            ReentersWall = reentersWall;
            ShelfClearance = shelfClearance;
        }

        // Жёсткие требования: корректный выход из измеряемой стены, полка не пересекает стену
        // и не выходит за помещение.
        public bool Admissible { get; }
        public bool Preferred { get; }
        public double Clearance { get; }
        public string Issue { get; }
        // Нежелательные, но допустимые свойства диагонали (RT-057 C3).
        public bool CrossesWalls { get; }
        public bool ReentersWall { get; }
        public double ShelfClearance { get; }
    }

    // Предпочтительный визуальный просвет выноски толщины от соседних стен, доля высоты текста.
    private const double _thicknessLeaderClearanceRatio = 0.2;

    /// <summary>
    /// Геометрия ломаной выноски толщины стены относительно контура помещения (RT-057 C3):
    /// жёстко недопустимы только неверный начальный выход из измеряемой стены и полка,
    /// пересекающая стену или выходящая за помещение. Пересечение диагональю стен, сантехники
    /// и графики открывания дверей допустимо; пересечение стен помечается как нежелательное.
    /// </summary>
    private static ThicknessLeaderGeometry MeasureThicknessLeader(
        VirtualDimension dimension, TextBox text, int roomSide,
        ContourDimensionPlanner.RoomShape shape, PlanningOptions options) {
        if(text?.Leader is null || shape is null) {
            return new ThicknessLeaderGeometry(true, true, double.MaxValue, null);
        }
        int segment = text.Segment;
        var direction = dimension.Direction;
        double tolerance = options.CoordinateTolerance;
        var origin = text.Leader[0];
        var bend = text.Leader[1];
        var shelf = GetLeaderShelf(text);
        double a0 = Math.Min(dimension.Anchors[segment].Coordinate, dimension.Anchors[segment + 1].Coordinate);
        double a1 = Math.Max(dimension.Anchors[segment].Coordinate, dimension.Anchors[segment + 1].Coordinate);
        double face = roomSide < 0 ? a0 : a1;
        double originAlong = origin.Dot(direction), bendAlong = bend.Dot(direction);
        var source = dimension.Sources.FirstOrDefault(s => s.StartsWith("Толщина стены "));
        long? wallId = source is not null && long.TryParse(source.Split(' ').Last(), out var parsed) ? parsed : null;
        bool admissible = true;
        string issue = null;
        void Fail(string message) {
            if(admissible) {
                admissible = false;
                issue = message;
            }
        }
        List<Point2D> free = null;
        bool earlyCross = false;
        bool freeCross = false;
        bool reentersWall = false;
        if(originAlong < a0 - tolerance || originAlong > a1 + tolerance) {
            Fail("начало выноски вне тела измеряемой стены");
        } else if((bendAlong - face) * roomSide <= tolerance) {
            Fail("изгиб выноски в теле или на грани измеряемой стены");
        } else if(Math.Abs(bendAlong - originAlong) <= _axisTolerance) {
            Fail("диагональ выноски параллельна грани измеряемой стены");
        } else {
            double inside = (face + roomSide * tolerance - originAlong) / (bendAlong - originAlong);
            double before = (face - roomSide * tolerance - originAlong) / (bendAlong - originAlong);
            if(inside <= 0 || inside >= 1) {
                Fail("свободная часть диагонали короче допуска");
            } else {
                free = [origin + (bend - origin) * inside, bend];
                if(before > 0 && before < 1) {
                    var early = origin + (bend - origin) * before;
                    earlyCross = shape.Segments.Any(s => Intersects([origin, early], [s.Start, s.End]));
                }
                freeCross = !shape.ContainsShape(free);
                // Повторный заход в грань измеряемой стены — частный случай пересечения стены;
                // теперь это нежелательное свойство, а не жёсткий запрет.
                if(freeCross) {
                    for(int i = 0; i < shape.Segments.Count; i++) {
                        var seg = shape.Segments[i];
                        var id = i < shape.SegmentSources.Count ? shape.SegmentSources[i] : null;
                        if(id is not null && id != ElementId.InvalidElementId && wallId == IdValue(id)
                           && Intersects(free, [seg.Start, seg.End])) {
                            reentersWall = true;
                            break;
                        }
                    }
                }
            }
        }
        // Полка — жёсткое ограничение: пересечение стены и выход за помещение недопустимы.
        if(admissible && !shape.ContainsShape(shelf)) {
            Fail("полка выходит за помещение или пересекает стену");
        }
        bool crossesWalls = earlyCross || freeCross;
        double clearance = double.MaxValue;
        double shelfClearance = double.MaxValue;
        for(int i = 0; i < shape.Segments.Count; i++) {
            var seg = shape.Segments[i];
            var id = i < shape.SegmentSources.Count ? shape.SegmentSources[i] : null;
            if(id is not null && id != ElementId.InvalidElementId && wallId == IdValue(id)) {
                continue;
            }
            var line = new List<Point2D> { seg.Start, seg.End };
            shelfClearance = Math.Min(shelfClearance, Distance(shelf, line));
            clearance = Math.Min(clearance, shelfClearance);
            if(free is not null) {
                clearance = Math.Min(clearance, Distance(free, line));
            }
        }
        bool preferred = !admissible || !crossesWalls
                         && clearance >= options.TextSize * _thicknessLeaderClearanceRatio - tolerance;
        return new ThicknessLeaderGeometry(admissible, preferred, clearance, issue,
            crossesWalls, reentersWall, shelfClearance);
    }

    private static long IdValue(ElementId id) {
#if REVIT_2024_OR_GREATER
        return id.Value;
#else
        return id.IntegerValue;
#endif
    }

    internal static ThicknessPlacement FindWallThicknessTextPlacement(
        VirtualDimension dimension, int roomSide,
        ContourDimensionPlanner.RoomShape shape, PlanningOptions options,
        IReadOnlyDictionary<VirtualDimension, PlanningOptions> neighbors, PlanningOptions obstacles,
        out TextOffset straight, TextOffset existing = null, bool extendSearch = false) {
        straight = null;
        int segment = dimension.WallThicknessSegment.Value;
        Func<IReadOnlyList<Point2D>, bool> fitsRoom = shape.ContainsShape;
        var standard = GetTextBox(dimension, segment, dimension.LinePosition, null, 0, options);
        if(standard is null || options.TextSize <= options.CoordinateTolerance) {
            return null;
        }
        // Берём только те размеры, графика которых может достать до области поиска подписи.
        var center = ToWorld(dimension, (dimension.Anchors[segment].Coordinate
                                         + dimension.Anchors[segment + 1].Coordinate) / 2, dimension.LinePosition);
        double maxDiagonal = options.TextSize * _maxThicknessDiagonalRatio;
        double maxRun = standard.Value / 2
            + options.TextSize * (_outsideGapRatio + (_wallThicknessLeaderSteps - 1) * _shiftStepRatio);
        double radius = Math.Max(maxRun + standard.Width, maxRun * _wallThicknessLeaderSlopes.Max()
            + options.TextAllowance);
        var dimensions = neighbors.Where(pair => pair.Key != dimension && IsNear(pair.Key, pair.Value))
            .Select(pair => pair.Key)
            .Append(dimension).ToList();
        PlanningOptions GetOptions(VirtualDimension other) => other == dimension ? options : neighbors[other];
        var otherTexts = dimensions.SelectMany(d => GetTextBoxes(d, d.LinePosition, GetOptions(d)))
            .Where(t => t.Dimension != dimension || t.Segment != segment).ToList();
        var foreignLines = dimensions.Where(d => d != dimension).Select(d => GetDimensionLine(d, d.LinePosition))
            .Concat(dimensions.Where(d => d != dimension)
                .SelectMany(d => GetWitnessLines(d, d.LinePosition, GetOptions(d)).Select(w => w.Line))).ToList();
        var ownLines = GetWitnessLines(dimension, dimension.LinePosition, options).Select(w => w.Line)
            .Append(GetDimensionLine(dimension, dimension.LinePosition));
        var lines = foreignLines.Concat(ownLines).ToList();
        double lineGap = options.TextSize * _wallThicknessLineGapRatio;
        double leaderGap = options.TextSize * _leaderTextGapRatio;
        var thicknessLine = new[] {
            ToWorld(dimension, dimension.Anchors[segment].Coordinate, dimension.LinePosition),
            ToWorld(dimension, dimension.Anchors[segment + 1].Coordinate, dimension.LinePosition)
        };
        // Сохраняем тот же просвет, когда размерную линию ставим после уже созданной полки.
        double shelfGap = Math.Max(lineGap, options.CoordinateTolerance);
        if(otherTexts.Any(other => Intersects(thicknessLine, other.Corners)
            || (other.Leader != null && Distance(thicknessLine, GetLeaderShelf(other)) <= shelfGap))) {
            return null;
        }
        bool tooLong = false;
        // У крайней толщины продлеваем только свободный конец цепочки. Ломаную сохраняем для отката.
        if(!extendSearch && existing is null && dimension.CanExtendThickness(segment, roomSide)) {
            double step = options.TextSize * _shiftStepRatio;
            for(int i = 1; i <= 3; i++) {
                double along = roomSide * ((standard.Value + standard.Width) / 2 + i * step);
                var offset = new TextOffset(along, 0, ShiftOutside);
                var text = GetTextBox(dimension, segment, dimension.LinePosition, offset, 0, options);
                if(TryPlace(text, out _) && HasInkClearance(text)
                   && !CrossesGrid(text, obstacles.GridLines, options, options.TextSize * _gridPrintGapRatio)) {
                    straight = offset;
                    break;
                }
            }
        }
        ThicknessPlacement best = null;
        // После удаления дублей меняем только высоту уже созданной полки.
        if(existing != null) {
            var existingText = GetTextBox(dimension, segment, dimension.LinePosition, existing, 0, options);
            var existingGeometry = MeasureThicknessLeader(dimension, existingText, roomSide, shape, options);
            return AdjustShelf(new ThicknessPlacement(existing, false, 0,
                ShelfCrossesDoorArc(existingText),
                residual: !existingGeometry.Admissible, tight: !existingGeometry.Preferred,
                crossesWalls: existingGeometry.CrossesWalls, shelfObstacle: ShelfHitsObstacles(existingText)));
        }
        double increment = options.TextSize * _shiftStepRatio;
        for(int i = 0; !extendSearch && i < _wallThicknessLeaderSteps; i++) {
            double run = standard.Value / 2 + options.TextSize * _outsideGapRatio + i * increment;
            double along = roomSide * (run + standard.Width / 2);
            if(best is { Residual: false, CrossesLines: false, CrossesArc: false, CrossesWalls: false,
                    ShelfObstacle: false } clear && clear.Cost < Math.Abs(along)) {
                break;
            }
            foreach(double slope in _wallThicknessLeaderSlopes) {
                Evaluate(new TextOffset(along, run * slope, ShiftLeader, true));
                Evaluate(new TextOffset(along, -run * slope, ShiftLeaderOtherSide, true));
            }
        }
        // У двери или при превышении длины подбираем высоту полки независимо от вылета.
        if(extendSearch || best is null && tooLong) {
            for(double run = standard.Value / 2 + options.TextSize * _outsideGapRatio;
                run < maxDiagonal; run += increment) {
                double along = roomSide * (run + standard.Width / 2);
                for(double lift = increment * 2; run * run + lift * lift <= maxDiagonal * maxDiagonal; lift += increment) {
                    Evaluate(new TextOffset(along, lift, ShiftLeader, true), true);
                    Evaluate(new TextOffset(along, -lift, ShiftLeaderOtherSide, true), true);
                }
            }
        }
        // Если длинная выноска разбивает цепочку, пробуем полку сразу за крайней засечкой толщины.
        if(best is null && tooLong && dimension.Anchors.Count > 2) {
            double searchStep = increment / 4;
            for(int i = 0; i <= 4; i++) {
                double along = roomSide * ((standard.Value + standard.Width) / 2 + i * searchStep);
                for(int j = 0; j <= 4; j++) {
                    double lift = increment + j * searchStep;
                    Evaluate(new TextOffset(along, lift, ShiftLeader, true), true);
                    Evaluate(new TextOffset(along, -lift, ShiftLeaderOtherSide, true), true);
                }
            }
        }
        ThicknessPlacement placement = best;
        if(placement is not null) {
            if(dimension.Anchors.Count == 2 && !placement.CrossesLines) {
                var offset = placement.Offset;
                // На общей границе двух помещений совмещаем полки соседних параллельных размеров.
                foreach(var other in otherTexts.Where(t => t.Leader != null && t.Dimension.Kind == "Openings"
                            && t.Dimension.Direction.DistanceTo(dimension.Direction) < _axisTolerance)) {
                    double joint = roomSide < 0 ? other.Dimension.Anchors[other.Segment].Coordinate - dimension.Max
                        : other.Dimension.Anchors[other.Segment + 1].Coordinate - dimension.Min;
                    double across = other.Dimension.LinePosition + other.Offset.Across - dimension.LinePosition;
                    if(Math.Abs(joint) > options.CoordinateTolerance
                       || Math.Abs(across - offset.Across) > options.TextSize * _shiftStepRatio
                       || Math.Abs(GetOptions(other.Dimension).TextGap - options.TextGap)
                       > options.CoordinateTolerance) {
                        continue;
                    }
                    var aligned = new TextOffset(offset.Along, across, offset.Mode, true);
                    var text = GetTextBox(dimension, segment, dimension.LinePosition, aligned, 0, options);
                    var alignedGeometry = MeasureThicknessLeader(dimension, text, roomSide, shape, options);
                    if(alignedGeometry.Admissible && HasInkClearance(text) && TryPlace(text, out bool crosses) && !crosses
                       && !CrossesGrid(text, obstacles.GridLines, options, options.TextSize * _gridPrintGapRatio)) {
                        return new ThicknessPlacement(aligned, false, placement.Cost,
                            ShelfCrossesDoorArc(text), aligned: true,
                            residual: false, tight: !alignedGeometry.Preferred,
                            crossesWalls: alignedGeometry.CrossesWalls, shelfObstacle: ShelfHitsObstacles(text));
                    }
                }
            }
            placement = AdjustShelf(placement);
            if(placement.CrossesLines) {
                // Меняем только наклон на уже выбранной стороне. Стоимость ряда при этом сохраняется.
                var current = placement.Offset;
                double gap = TickClearance(GetTextBox(dimension, segment, dimension.LinePosition, current, 0, options));
                double target = options.TextSize * _tickClearanceRatio;
                double reach = Math.Abs(current.Along) - standard.Width / 2;
                foreach(double slope in _wallThicknessLeaderSlopes) {
                    if(gap >= target) {
                        break;
                    }
                    double lift = Math.Sign(current.Across) * reach * slope;
                    var alternative = new TextOffset(current.Along, lift, current.Mode, true);
                    var text = GetTextBox(dimension, segment, dimension.LinePosition, alternative, 0, options);
                    double clearance = TickClearance(text);
                    var alternativeGeometry = MeasureThicknessLeader(dimension, text, roomSide, shape, options);
                    if(clearance > gap + GetTouchTolerance(options) && alternativeGeometry.Admissible && HasInkClearance(text)
                       && TryPlace(text, out bool crosses)
                       && !CrossesGrid(text, obstacles.GridLines, options, options.TextSize * _gridPrintGapRatio)) {
                        placement = new ThicknessPlacement(alternative, crosses, placement.Cost,
                            ShelfCrossesDoorArc(text),
                            residual: false, tight: !alternativeGeometry.Preferred,
                            crossesWalls: alternativeGeometry.CrossesWalls, shelfObstacle: ShelfHitsObstacles(text));
                        gap = clearance;
                    }
                }
            }
        }
        // Резервный поиск включается, только если стандартный перебор не дал геометрически
        // допустимого положения (RT-057). Корректные и «тесные» стандартные результаты не меняем.
        if(placement is null || placement.Residual) {
            ThicknessFallback fallbackInfo = null;
            if(placement is not null || tooLong) {
                var fallback = TryFallbackSearch(placement, out fallbackInfo);
                if(fallback is not null) {
                    var adjusted = AdjustShelf(fallback);
                    adjusted.Fallback = fallbackInfo;
                    MeasureAcceptedLeader(dimension, adjusted, shape, options);
                    return adjusted;
                }
            }
            // Линия и сечение уже проверены. Отсутствие кандидата текста не отменяет сам размер.
            string reason = tooLong ? "превышен предел длины выноски" : "отклонены все положения вынесенного текста";
            if(placement is not null) {
                var failureText = GetTextBox(dimension, segment, dimension.LinePosition, placement.Offset, 0, options);
                reason = MeasureThicknessLeader(dimension, failureText, roomSide, shape, options).Issue
                    ?? "допустимое положение полки не найдено";
            }
            return new ThicknessPlacement(new TextOffset(0, 0, ShiftStandard), false, 0,
                standard: true, standardReason: reason, fallback: fallbackInfo);
        }
        return placement;

        double TickClearance(TextBox text) {
            double distance = double.MaxValue;
            foreach(var other in dimensions) {
                if(other == dimension) {
                    continue;
                }
                foreach(var anchor in other.Anchors) {
                    var tick = ToWorld(other, anchor.Coordinate, other.LinePosition);
                    distance = Math.Min(distance, PointSegmentDistance(tick, text.Leader[0], text.Leader[1]));
                }
            }
            return distance;
        }

        // Отводим полку на расстояние до половины высоты текста, сохраняя сторону и выбранный ряд.
        ThicknessPlacement AdjustShelf(ThicknessPlacement original) {
            var offset = original.Offset;
            var originalText = GetTextBox(dimension, segment, dimension.LinePosition, offset, 0, options);
            var originalGeometry = MeasureThicknessLeader(dimension, originalText, roomSide, shape, options);
            if(HasInkClearance(originalText) && originalGeometry.Admissible) {
                return original;
            }
            double step = options.TextSize / 8;
            for(int i = 1; i <= 4; i++) {
                double across = offset.Across - standard.Sign * step * i;
                if(Math.Sign(across) != Math.Sign(offset.Across) || Math.Abs(across) < options.TextSize * 0.4) {
                    break;
                }
                var adjusted = new TextOffset(offset.Along, across, offset.Mode, true);
                var text = GetTextBox(dimension, segment, dimension.LinePosition, adjusted, 0, options);
                bool crossesArc = ShelfCrossesDoorArc(text);
                var geometry = MeasureThicknessLeader(dimension, text, roomSide, shape, options);
                if(HasInkClearance(text) && geometry.Admissible && TryPlace(text, out bool crosses)
                   && (!crosses || original.CrossesLines)
                   && !CrossesGrid(text, obstacles.GridLines, options, options.TextSize * _gridPrintGapRatio)) {
                    // Сохраняем приоритет уже выбранного ряда при сравнении с другими рядами.
                    return new ThicknessPlacement(adjusted, crosses, original.Cost, crossesArc,
                        residual: false, tight: !geometry.Preferred,
                        crossesWalls: geometry.CrossesWalls, shelfObstacle: ShelfHitsObstacles(text));
                }
            }
            return original;
        }

        bool ShelfCrossesDoorArc(TextBox text) => CrossesShelfArc(text, obstacles, options.CoordinateTolerance);

        bool ShelfHitsObstacles(TextBox text) => CrossesShelfObstacle(text, obstacles);

        bool HasInkClearance(TextBox text) {
            var ink = GetInkBox(text, options);
            var padding = dimension.Perpendicular * (text.Sign * options.TextSize * _wallTextGapRatio);
            return fitsRoom(ink.Select(point => point + padding).ToList())
                   && lines.All(line => Distance(ink, line) >= (text.Leader is null
                       ? lineGap : options.TextSize * _wallTextGapRatio));
        }

        bool IsNear(VirtualDimension other, PlanningOptions otherOptions) {
            double along = center.Dot(other.Direction);
            double across = center.Dot(other.Perpendicular);
            double textPadding = otherOptions.TextSize * 2 + otherOptions.TextGap;
            double alongShift = other.TextOffsets.Values.Select(o => Math.Abs(o.Along)).DefaultIfEmpty().Max();
            double acrossShift = other.TextOffsets.Values.Select(o => Math.Abs(o.Across)).DefaultIfEmpty().Max();
            return along >= other.Min - radius - textPadding - alongShift
                   && along <= other.Max + radius + textPadding + alongShift
                   && across >= Math.Min(other.LinePosition - textPadding - acrossShift,
                       other.Anchors.Min(a => a.ExtentMin)) - radius
                   && across <= Math.Max(other.LinePosition + textPadding + acrossShift,
                       other.Anchors.Max(a => a.ExtentMax)) + radius;
        }

        bool TryPlace(TextBox text, out bool crossesLines) {
            crossesLines = false;
            if(!fitsRoom(text.Corners) || !fitsRoom(GetInkBox(text, options))
               || FindBeaconWallConflict(text, obstacles) != null || FindOpeningConflict(text, obstacles) != null
               || GetEquipmentConflict(text, obstacles) != null
               || otherTexts.Any(other => Distance(text.Corners, other.Corners) < leaderGap
                   || HasPrintConflict(text, other, options)
                   || (other.Leader != null && Distance(text.Corners, other.Leader) < leaderGap))
               || lines.Any(line => Distance(text.Corners, line) < lineGap)) {
                return false;
            }
            if(text.Leader is null) {
                var extension = GetExtension(text);
                var ink = GetInkBox(text, options);
                return fitsRoom(extension) && GetEquipmentConflict(text, obstacles, adjustInk: true) is null
                       && !obstacles.DoorLeaves.Any(leaf => Intersects(extension, leaf.Corners))
                       && !obstacles.DoorOpeningArcs.Any(arc => DistanceToDoorArc(
                           extension, arc, options.CoordinateTolerance) <= options.CoordinateTolerance)
                       && !ExtensionBlocked(extension, foreignLines, otherTexts, options)
                       && otherTexts.All(other =>
                           Distance(ink, GetInkBox(other, GetOptions(other.Dimension))) >= leaderGap);
            }
            var shelf = GetLeaderShelf(text);
            if(HasShelfLineConflict(text, dimensions, options)
               || lines.Any(line => Distance(shelf, line) < lineGap)
               || otherTexts.Any(other => Distance(text.Leader, other.Corners) < leaderGap)) {
                return false;
            }
            if((text.Leader[1] - text.Leader[0]).Length > maxDiagonal) {
                tooLong = true;
                return false;
            }
            crossesLines = foreignLines.Any(line => Distance(text.Leader, line) < lineGap);
            return true;
        }

        void Evaluate(TextOffset offset, bool alternative = false) {
            var text = GetTextBox(dimension, segment, dimension.LinePosition, offset, 0, options);
            if(!TryPlace(text, out bool crossesLines)) {
                return;
            }
            var geometry = MeasureThicknessLeader(dimension, text, roomSide, shape, options);
            bool crossesArc = ShelfCrossesDoorArc(text);
            bool shelfObstacle = ShelfHitsObstacles(text);
            // Графика дверей и сантехника влияют только на предпочтение полки. Текст проверен в TryPlace.
            if(alternative && !HasInkClearance(text)) {
                return;
            }
            var diagonal = text.Leader[1] - text.Leader[0];
            double cost = Math.Abs(offset.Along) + _leaderLengthWeight * diagonal.Length
                + Math.Abs(Math.Abs(diagonal.Dot(dimension.Direction)) - Math.Abs(offset.Across));
            if(diagonal.X * diagonal.Y < 0) {
                cost += options.TextSize * _shiftStepRatio;
            }
            if(CrossesGrid(text, obstacles.GridLines, options, options.TextSize * _gridPrintGapRatio)) {
                cost += options.TextSize;
            }
            // Предпочтительный просвет уточняет выбор только при равенстве существующих приоритетов,
            // чтобы не менять принятую раскладку ради просвета (допускается меньший просвет без проникновения).
            var candidate = (geometry.Admissible ? 0 : 1, crossesLines ? 1 : 0,
                geometry.CrossesWalls ? 1 : 0, crossesArc ? 1 : 0, shelfObstacle ? 1 : 0,
                cost, geometry.Preferred ? 0 : 1);
            var chosen = best is null ? (1, 1, 1, 1, 1, double.MaxValue, 1)
                : (best.Residual ? 1 : 0, best.CrossesLines ? 1 : 0, best.CrossesWalls ? 1 : 0,
                    best.CrossesArc ? 1 : 0, best.ShelfObstacle ? 1 : 0, best.Cost, best.Tight ? 1 : 0);
            if(candidate.CompareTo(chosen) < 0) {
                best = new ThicknessPlacement(offset, crossesLines, cost, crossesArc,
                    residual: !geometry.Admissible, tight: !geometry.Preferred,
                    crossesWalls: geometry.CrossesWalls, shelfObstacle: shelfObstacle);
            }
        }

        // Ограниченный резервный поиск (RT-057): независимое локальное варьирование along и across
        // около минимального вылета и границ препятствий. Сначала с прежним пределом 3,25h,
        // затем (только при отсутствии результата) с резервным пределом 3,5h.
        ThicknessPlacement TryFallbackSearch(ThicknessPlacement current, out ThicknessFallback info) {
            var result = new ThicknessFallback {
                Reason = current is null
                    ? "стандартный перебор не нашёл кандидата при ограничении длины диагонали"
                    : "стандартный перебор не дал геометрически допустимого кандидата"
            };
            double tolerance = options.CoordinateTolerance;
            double position = dimension.LinePosition;
            var perpendicular = dimension.Perpendicular;
            int textSign = standard.Sign;
            double lowConst = textSign > 0
                ? options.TextGap + tolerance
                : -(options.TextGap + options.TextSize) + tolerance;
            double highConst = textSign > 0
                ? options.TextGap + options.TextSize - tolerance
                : -options.TextGap - tolerance;
            var alongs = new List<double>();
            void AddAlong(double value) {
                if(alongs.All(a => Math.Abs(a - value) > tolerance)) {
                    alongs.Add(value);
                }
            }
            double baseAlong = roomSide * (standard.Value / 2 + standard.Width / 2);
            for(int k = -1; k <= 2; k++) {
                AddAlong(baseAlong + roomSide * k * increment / 2);
            }
            for(int i = 0; i < _wallThicknessLeaderSteps; i++) {
                double run = standard.Value / 2 + options.TextSize * _outsideGapRatio + i * increment;
                AddAlong(roomSide * (run + standard.Width / 2));
            }
            void AddValue(List<double> list, double value) {
                if(list.All(a => Math.Abs(a - value) > tolerance)) {
                    list.Add(value);
                }
            }
            var boundaryAcross = new List<double>();
            void AddObstacle(double minAcross, double maxAcross, double pad) {
                AddValue(boundaryAcross, maxAcross + pad + tolerance - position - lowConst);
                AddValue(boundaryAcross, minAcross - pad - tolerance - position - highConst);
            }
            double equipmentPad = options.TextSize * _equipmentClearanceRatio;
            foreach(var equipment in obstacles.EquipmentBounds) {
                AddObstacle(equipment.Min.Dot(perpendicular), equipment.Max.Dot(perpendicular), equipmentPad);
            }
            double wallPad = options.TextSize * _thicknessLeaderClearanceRatio + options.TextGap + tolerance;
            foreach(var wallSegment in shape.Segments) {
                double a = wallSegment.Start.Dot(perpendicular);
                double b = wallSegment.End.Dot(perpendicular);
                AddObstacle(Math.Min(a, b), Math.Max(a, b), wallPad);
            }
            var standardAcross = new List<double>();
            for(int i = 0; i < _wallThicknessLeaderSteps; i++) {
                double run = standard.Value / 2 + options.TextSize * _outsideGapRatio + i * increment;
                foreach(double slope in _wallThicknessLeaderSlopes) {
                    AddValue(standardAcross, run * slope);
                    AddValue(standardAcross, -run * slope);
                }
            }
            var pairs = new List<(double Along, double Across)>();
            var seen = new HashSet<(long, long)>();
            double keyStep = Math.Max(tolerance, 1e-9);
            void AddPair(double along, double across) {
                if(pairs.Count >= _fallbackMaxCandidates) {
                    return;
                }
                var key = ((long)Math.Round(along / keyStep), (long)Math.Round(across / keyStep));
                if(seen.Add(key)) {
                    pairs.Add((along, across));
                }
            }
            foreach(var along in alongs) {
                foreach(var across in boundaryAcross) {
                    AddPair(along, across);
                }
            }
            foreach(var along in alongs.Where(a => Math.Abs(a - baseAlong) <= increment)) {
                foreach(var across in standardAcross) {
                    AddPair(along, across);
                }
            }
            var rejected = new Dictionary<string, int>();
            void Reject(string reason) {
                rejected[reason] = rejected.TryGetValue(reason, out int count) ? count + 1 : 1;
            }
            string DescribeRejects(Dictionary<string, int> counts) {
                return counts.Count == 0
                    ? "-"
                    : string.Join(", ", counts.OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value}"));
            }
            ThicknessPlacement bestFallback = null;
            (int CrossesLines, int CrossesWalls, int CrossesArc, int ShelfObstacle, double Cost, double Diagonal,
                int Tight) bestKey = default;
            bool hasBest = false;
            int checkedNow = 0;
            void EvaluateFallback(TextOffset offset) {
                checkedNow++;
                var text = GetTextBox(dimension, segment, position, offset, 0, options);
                if(text?.Leader is null) {
                    Reject("нет текста");
                    return;
                }
                var leader = text.Leader[1] - text.Leader[0];
                if(leader.Length > maxDiagonal + tolerance) {
                    Reject("длина диагонали");
                    return;
                }
                if(!TryPlace(text, out bool crossesLines)) {
                    Reject("конфликт размещения");
                    return;
                }
                var geometry = MeasureThicknessLeader(dimension, text, roomSide, shape, options);
                if(!geometry.Admissible) {
                    Reject("геометрия выноски");
                    return;
                }
                bool crossesArc = ShelfCrossesDoorArc(text);
                bool shelfObstacle = ShelfHitsObstacles(text);
                double cost = Math.Abs(offset.Along) + _leaderLengthWeight * leader.Length
                    + Math.Abs(Math.Abs(leader.Dot(dimension.Direction)) - Math.Abs(offset.Across));
                if(leader.X * leader.Y < 0) {
                    cost += options.TextSize * _shiftStepRatio;
                }
                if(CrossesGrid(text, obstacles.GridLines, options, options.TextSize * _gridPrintGapRatio)) {
                    cost += options.TextSize;
                }
                var key = (crossesLines ? 1 : 0, geometry.CrossesWalls ? 1 : 0, crossesArc ? 1 : 0,
                    shelfObstacle ? 1 : 0, cost, leader.Length, geometry.Preferred ? 0 : 1);
                if(!hasBest || key.CompareTo(bestKey) < 0) {
                    hasBest = true;
                    bestKey = key;
                    bestFallback = new ThicknessPlacement(offset, crossesLines, cost, crossesArc,
                        residual: false, tight: !geometry.Preferred,
                        crossesWalls: geometry.CrossesWalls, shelfObstacle: shelfObstacle);
                }
            }
            maxDiagonal = options.TextSize * _maxThicknessDiagonalRatio;
            foreach(var (along, across) in pairs) {
                EvaluateFallback(new TextOffset(along, across, across >= 0 ? ShiftLeader : ShiftLeaderOtherSide, true));
            }
            int checkedLevel1 = checkedNow;
            var rejectedLevel1 = new Dictionary<string, int>(rejected);
            int level = hasBest ? 1 : 0;
            int checkedLevel2 = 0;
            var rejectedLevel2 = new Dictionary<string, int>();
            if(!hasBest) {
                // Резервный предел 3,5h действует только внутри этого поиска, глобальный предел не меняется.
                maxDiagonal = options.TextSize * _maxThicknessDiagonalFallbackRatio;
                checkedNow = 0;
                rejected.Clear();
                foreach(var (along, across) in pairs) {
                    EvaluateFallback(new TextOffset(along, across, across >= 0 ? ShiftLeader : ShiftLeaderOtherSide, true));
                }
                checkedLevel2 = checkedNow;
                rejectedLevel2 = new Dictionary<string, int>(rejected);
                level = hasBest ? 2 : 0;
            }
            result.Candidates = pairs.Count;
            result.CheckedLevel1 = checkedLevel1;
            result.CheckedLevel2 = checkedLevel2;
            result.RejectedLevel1 = DescribeRejects(rejectedLevel1);
            result.RejectedLevel2 = DescribeRejects(rejectedLevel2);
            result.Level = level;
            info = result;
            return bestFallback;
        }
    }

    private static bool CrossesShelfArc(TextBox text, PlanningOptions obstacles, double tolerance) {
        var shelf = GetLeaderShelf(text);
        return obstacles.DoorOpeningArcs.Any(arc => !arc.IsWindow
            && DistanceToDoorArc(shelf, arc, tolerance) <= tolerance);
    }

    // Пересечение полки с сантехникой или полотном двери — нежелательное свойство, не запрет (C3).
    private static bool CrossesShelfObstacle(TextBox text, PlanningOptions obstacles) {
        if(text?.Leader is null) {
            return false;
        }
        var shelf = GetLeaderShelf(text);
        return obstacles.EquipmentBounds.Any(e => Intersects(shelf, EquipmentCorners(e.Min, e.Max)))
               || obstacles.DoorLeaves.Any(leaf => Intersects(shelf, leaf.Corners));
    }

    // Изгиб Revit может отличаться от расчётного. Проверяем его до Commit, пока возможен откат.
    internal static bool TryWithBendCheck(VirtualDimension dimension, TextOffset offset,
        ContourDimensionPlanner.RoomShape shape, PlanningOptions options, bool secondLevel, Func<bool> apply) {
        if(!offset.Leader) {
            return apply();
        }
        dimension.ValidateThicknessBend = bend => {
            var text = GetTextBox(dimension, dimension.WallThicknessSegment.Value, dimension.LinePosition,
                offset, 0, options);
            text.Leader[1] = bend;
            double limit = secondLevel ? _maxThicknessDiagonalFallbackRatio : _maxThicknessDiagonalRatio;
            return (bend - text.Leader[0]).Length <= limit * options.TextSize + _axisTolerance
                   && MeasureThicknessLeader(dimension, text, Math.Sign(offset.Along), shape, options).Admissible;
        };
        try {
            return apply();
        } finally {
            dimension.ValidateThicknessBend = null;
        }
    }

    // В Replay доступен расчётный изгиб. После создания используем точку, возвращённую Revit.
    internal static void MeasureAcceptedLeader(VirtualDimension dimension, ThicknessPlacement placement,
        ContourDimensionPlanner.RoomShape shape, PlanningOptions options, PlanningOptions actualObstacles = null) {
        var offset = placement.Offset;
        var text = GetTextBox(dimension, dimension.WallThicknessSegment.Value, dimension.LinePosition,
            offset, 0, options);
        if(actualObstacles != null && dimension.ActualWallThicknessLeaderEnd is Point2D bend) {
            text.Leader[1] = bend;
            placement.CrossesArc = CrossesShelfArc(text, actualObstacles, options.CoordinateTolerance);
            placement.ShelfObstacle = CrossesShelfObstacle(text, actualObstacles);
        }
        var geometry = MeasureThicknessLeader(dimension, text, Math.Sign(offset.Along), shape, options);
        placement.Diagonal = (text.Leader[1] - text.Leader[0]).Length;
        placement.Clearance = geometry.Clearance;
        placement.ShelfClearance = geometry.ShelfClearance;
        placement.ShelfValid = geometry.Admissible;
        placement.CrossesWalls = geometry.CrossesWalls;
        placement.ReentersWall = geometry.ReentersWall;
        if(placement.Fallback is { } fallback) {
            fallback.AfterShelfValid = geometry.Admissible;
            fallback.Diagonal = placement.Diagonal;
            fallback.Clearance = placement.Clearance;
            fallback.Along = offset.Along;
            fallback.Across = offset.Across;
        }
    }

    private static bool HasShelfLineConflict(
        TextBox text, IReadOnlyList<VirtualDimension> dimensions, PlanningOptions options) {
        if(text.Leader is null) {
            return false;
        }
        var shelf = GetLeaderShelf(text);
        double gap = options.TextSize * _leaderShelfGapRatio;
        return dimensions.Any(d => d != text.Dimension
            && Math.Abs(d.Direction.Cross(text.Dimension.Direction)) <= _axisTolerance
            && Distance(shelf, GetDimensionLine(d, d.LinePosition)) < gap);
    }

    internal static bool IsThicknessLeaderClear(VirtualDimension dimension, TextOffset offset,
        ContourDimensionPlanner.RoomShape shape, int roomSide,
        IReadOnlyDictionary<VirtualDimension, PlanningOptions> neighbors, PlanningOptions obstacles) {
        var options = neighbors[dimension];
        var text = GetTextBox(dimension, dimension.WallThicknessSegment.Value, dimension.LinePosition,
            offset, 0, options);
        if(text?.Leader is null) {
            return false;
        }
        if(!MeasureThicknessLeader(dimension, text, roomSide, shape, options).Admissible) {
            return false;
        }
        var lines = neighbors.Where(pair => pair.Key != dimension).SelectMany(pair =>
            GetWitnessLines(pair.Key, pair.Key.LinePosition, pair.Value).Select(w => w.Line)
                .Append(GetDimensionLine(pair.Key, pair.Key.LinePosition)));
        var shelf = GetLeaderShelf(text);
        // Пересечение графики дверей/сантехники по RT-057 C3 допустимо; сохраняем проверку
        // только жёсткой геометрии (полка) и чужих размерных/вспомогательных линий.
        return lines.All(line => Distance(text.Leader, line) > options.CoordinateTolerance
                                 && Distance(shelf, line) > options.CoordinateTolerance);
    }

    private static bool IsLeaderPathClear(
        List<Point2D> leader, List<Point2D> shelf, IEnumerable<List<Point2D>> lines,
        PlanningOptions obstacles, double tolerance) {
        return lines.All(line => Distance(leader, line) > tolerance && Distance(shelf, line) > tolerance)
               && obstacles.DoorLeaves.All(leaf => !Intersects(leader, leaf.Corners)
                   && !Intersects(shelf, leaf.Corners))
               && obstacles.DoorOpeningArcs.All(arc => DistanceToDoorArc(leader, arc, tolerance) > tolerance
                   && DistanceToDoorArc(shelf, arc, tolerance) > tolerance);
    }

    /// <summary>
    /// Первый конфликт размера dimension, если поставить его размерную линию в положение position:
    /// его тексты с текстами и линиями размеров others и тексты others с его линиями. Null, если конфликтов нет.
    /// Текст шире сегмента конфликтом не считается.
    /// </summary>
    public static string FindConflict(
        VirtualDimension dimension,
        double position,
        IEnumerable<VirtualDimension> others,
        PlanningOptions options,
        Func<VirtualDimension, PlanningOptions> getOtherOptions = null) {
        dimension.ThrowIfNull();
        others.ThrowIfNull();
        options.ThrowIfNull();

        var texts = GetTextBoxes(dimension, position, options).ToList();
        var line = GetDimensionLine(dimension, position);
        var witnesses = GetWitnessLines(dimension, position, options).Select(w => w.Line).ToList();
        foreach(var other in others.Where(d => d != dimension)) {
            var otherOptions = getOtherOptions?.Invoke(other) ?? options;
            var otherTexts = GetTextBoxes(other, other.LinePosition, otherOptions).ToList();
            if(texts.Any(t => otherTexts.Any(o => Intersects(t.Corners, o.Corners)))) {
                return $"{TextText} с размером {Names(other)}";
            }
            var otherLine = GetDimensionLine(other, other.LinePosition);
            var otherWitnesses = GetWitnessLines(other, other.LinePosition, otherOptions).Select(w => w.Line).ToList();
            if(texts.Any(t => Intersects(t.Corners, otherLine))
               || otherTexts.Any(o => Intersects(o.Corners, line))) {
                return $"{TextLine} с размером {Names(other)}";
            }
            if(texts.Any(t => otherWitnesses.Any(w => Intersects(t.Corners, w)))
               || otherTexts.Any(o => witnesses.Any(w => Intersects(o.Corners, w)))) {
                return $"{TextWitness} с размером {Names(other)}";
            }
        }
        return null;
    }

    /// <summary>
    /// Сдвиг текстов (D68), конфликт которых не устранил перенос размерных линий, и текстов шире сегмента.
    /// Кандидаты: вдоль сегмента, на другую сторону линии, за сегмент (только на свободном конце цепочки, D70),
    /// на выноске (D70), в том числе дальние. Годен кандидат без конфликтов с текстами (в т.ч. своими),
    /// выносками и линиями размеров помещения с запасом вдоль на шаг сдвига; текст и выноска - внутри
    /// помещения (fitsRoom, D69). Из годных берется самый дешевый (D71): цена вида сдвига, длина сдвига
    /// или выноски, штраф за близость к соседям и за пересечение выноской чужой линии.
    /// Тексты обходятся по порядку, сдвинутые учитываются дальше; затем до _improvementPasses проходов
    /// улучшения (D73). Текст, который линия лишь задевает (допуск касания), не сдвигается.
    /// </summary>
    public static void Place(
        List<VirtualDimension> dimensions,
        Func<IReadOnlyList<Point2D>, bool> fitsRoom,
        IReadOnlyList<Segment2D> contour,
        PlanningOptions options,
        List<string> log,
        ISet<VirtualDimension> movable = null) {
        dimensions.ThrowIfNull();
        fitsRoom.ThrowIfNull();
        contour.ThrowIfNull();
        options.ThrowIfNull();
        log.ThrowIfNull();

        // Первый проход: тексты по порядку, сдвинутые учитываются дальше
        var targets = new List<TextTarget>();
        foreach(var dimension in dimensions.Where(d => movable is null || movable.Contains(d))) {
            for(int i = 0; i + 1 < dimension.Anchors.Count; i++) {
                // При переносе цепочки сохраняем удачные места соседей. Переставляем лишь текст,
                // которому действительно помешала новая линия или ее вспомогательные линии.
                if(movable != null) {
                    dimension.TextOffsets.TryGetValue(i, out var currentOffset);
                    var current = GetTextBox(
                        dimension, i, dimension.LinePosition, currentOffset, -GetTouchTolerance(options), options);
                    if(current is null || ((currentOffset != null
                        || current.Width <= current.Value + options.CoordinateTolerance)
                       && FindCandidateConflict(current, dimensions, fitsRoom, options) is null)) {
                        continue;
                    }
                    dimension.TextOffsets.Remove(i);
                }
                string reason = FindPlacementReason(dimension, i, dimensions, options);
                if(reason is null) {
                    continue;
                }
                var target = new TextTarget(dimension, i, reason);
                (target.Offset, target.Crosses) = ChooseTextOffset(dimension, i, dimensions, fitsRoom, contour, options);
                if(target.Offset != null) {
                    dimension.TextOffsets[i] = target.Offset;
                }
                targets.Add(target);
            }
        }

        // Следующие проходы (D73): каждый текст заново выбирает место, когда остальные уже стоят;
        // текст, конфликт которого исчез после сдвига соседей, возвращается на место
        for(int pass = 0; pass < _improvementPasses; pass++) {
            bool changed = false;
            foreach(var target in targets.Where(t => !t.Restored)) {
                var dimension = target.Dimension;
                dimension.TextOffsets.Remove(target.Segment);
                if(FindPlacementReason(dimension, target.Segment, dimensions, options) is null) {
                    target.Offset = null;
                    target.Restored = true;
                    changed = true;
                    continue;
                }
                var (offset, crosses) = ChooseTextOffset(dimension, target.Segment, dimensions, fitsRoom, contour, options);
                if(offset != null && !SameOffset(offset, target.Offset)) {
                    target.Offset = offset;
                    target.Crosses = crosses;
                    changed = true;
                }
                if(target.Offset != null) {
                    dimension.TextOffsets[target.Segment] = target.Offset;
                }
            }
            if(!changed) {
                break;
            }
        }

        foreach(var target in targets) {
            var text = GetTextBox(target.Dimension, target.Segment, target.Dimension.LinePosition, null, 0, options);
            if(target.Restored) {
                log.Add($"Текст {Describe(text)} ({target.Reason}): на месте - конфликт ушел после сдвига соседей");
            } else if(target.Offset is null) {
                log.Add($"Текст {Describe(text)} ({target.Reason}): сдвиг не найден");
            } else {
                log.Add($"Текст {Describe(text)} ({target.Reason}): сдвинут {target.Offset.Mode}, "
                        + $"вдоль {Mm(target.Offset.Along)} мм"
                        + (target.Crosses ? ", выноска пересекает линию размера" : ""));
            }
        }
    }

    /// <summary>
    /// Остаточные проблемы текущей раскладки и цена сдвигов. Используется только при локальном переносе
    /// цепочки: сначала устраняем проблемы, затем предпочитаем короткие сдвиги и выноски (D75).
    /// </summary>
    internal static (int Problems, double Cost) GetLayoutScore(
        List<VirtualDimension> dimensions,
        Func<IReadOnlyList<Point2D>, bool> fitsRoom,
        PlanningOptions options) {
        int problems = 0;
        double cost = 0;
        foreach(var dimension in dimensions) {
            foreach(var text in GetTextBoxes(dimension, dimension.LinePosition, options, -GetTouchTolerance(options))) {
                if(HasLayoutProblem(text, dimensions, fitsRoom, options)) {
                    problems++;
                }
                if(text.Offset != null) {
                    cost += Math.Abs(text.Offset.Along) + Math.Abs(text.Offset.Across);
                    if(text.Leader != null) {
                        cost += options.TextSize * _leaderPenaltyRatio
                                + _leaderLengthWeight * (text.Leader[1] - text.Leader[0]).Length;
                    }
                }
            }
        }
        return (problems, cost);
    }

    internal static HashSet<(VirtualDimension Dimension, int Segment)> GetLayoutProblems(
        List<VirtualDimension> dimensions,
        Func<IReadOnlyList<Point2D>, bool> fitsRoom,
        PlanningOptions options) {
        var problems = dimensions.SelectMany(d => GetTextBoxes(d, d.LinePosition, options, -GetTouchTolerance(options)))
            .Where(t => HasLayoutProblem(t, dimensions, fitsRoom, options))
            .Select(t => (t.Dimension, t.Segment));
        return new HashSet<(VirtualDimension, int)>(problems);
    }

    internal static bool AreCrossingChains(VirtualDimension a, VirtualDimension b) {
        return Math.Abs(a.Direction.Dot(b.Direction)) <= _axisTolerance
               && Intersects(GetDimensionLine(a, a.LinePosition), GetDimensionLine(b, b.LinePosition));
    }

    internal static bool IsChainPairClear(RoomRunResult trial, ContourDimensionPlanner.RoomShape shape) {
        var options = trial.PlanningOptions;
        var texts = trial.Dimensions.SelectMany(d => GetTextBoxes(d, d.LinePosition, options)).ToList();
        return texts.All(t => !HasLayoutProblem(t, trial.Dimensions, shape.ContainsShape, options)
                              && GetEquipmentConflict(t, options) is null
                              && !CrossesGrid(t, options.GridLines, options, options.TextSize * _gridPrintGapRatio)
                              && !texts.Any(other => other != t && HasPrintConflict(t, other, options)));
    }

    internal static bool HasDoorConflict(
        VirtualDimension dimension, PlanningOptions options, bool withMargin = false, int segment = 0) {
        dimension.TextOffsets.TryGetValue(segment, out var offset);
        double margin = withMargin ? options.TextSize * _shiftStepRatio : -GetTouchTolerance(options);
        var text = GetTextBox(dimension, segment, dimension.LinePosition, offset, margin, options);
        return text != null && FindOpeningConflict(text, options)?.Kind is TextDoor or TextDoorArc;
    }

    internal static IEnumerable<TextOffset> GetAlongOffsets(
        VirtualDimension dimension, int segment, PlanningOptions options) {
        var text = GetTextBox(dimension, segment, dimension.LinePosition, null, 0, options);
        if(text is null || text.Width > text.Value + options.CoordinateTolerance) {
            yield break;
        }
        yield return new TextOffset(0, 0, ShiftAlong);
        foreach(var (offset, _) in GetTextOffsets(
                    text, false, segment == 0, segment == dimension.Anchors.Count - 2,
                    options.TextSize * _shiftStepRatio, options).TakeWhile(c => c.Offset.Mode == ShiftAlong)) {
            yield return offset;
        }
    }

    internal static bool CanPlaceAlong(
        VirtualDimension dimension, int segment, TextOffset offset,
        RoomRunResult room, ContourDimensionPlanner.RoomShape shape, bool withMargin = true) {
        var options = room.PlanningOptions;
        double margin = withMargin ? options.TextSize * _shiftStepRatio : 0;
        var text = GetTextBox(dimension, segment, dimension.LinePosition, offset, margin, options);
        return FindCandidateConflict(text, room.Dimensions, shape.ContainsShape, options) is null
               && !HasShelfLineConflict(text, room.Dimensions, options)
               && GetEquipmentConflict(text, options) is null
               && !CrossesGrid(text, options.GridLines, options, options.TextSize * _gridPrintGapRatio);
    }

    internal static IEnumerable<(VirtualDimension Line, int Segment)> GetLinesCrossingDefaultText(
        VirtualDimension dimension, IEnumerable<int> segments, IEnumerable<VirtualDimension> lines,
        PlanningOptions options) {
        foreach(int segment in segments) {
            var text = GetTextBox(dimension, segment, dimension.LinePosition, null, 0, options);
            if(text is null) {
                continue;
            }
            foreach(var line in lines.Where(d => Intersects(text.Corners, GetDimensionLine(d, d.LinePosition)))) {
                yield return (line, segment);
            }
        }
    }

    internal static Dictionary<int, ElementId> GetEquipmentConflicts(
        VirtualDimension dimension, PlanningOptions options, ISet<int> adjustInk = null) {
        var result = new Dictionary<int, ElementId>();
        foreach(var text in GetTextBoxes(dimension, dimension.LinePosition, options)) {
            if(GetEquipmentConflict(text, options, adjustInk?.Contains(text.Segment) == true) is ElementId hit) {
                result.Add(text.Segment, hit);
            }
        }
        return result;
    }

    private static ElementId GetEquipmentConflict(TextBox text, PlanningOptions options, bool adjustInk = false) {
        double clearance = options.TextSize * _equipmentClearanceRatio;
        var padding = new Point2D(clearance, clearance);
        var box = adjustInk ? GetInkBox(text, options) : text.Corners;
        return options.EquipmentBounds.FirstOrDefault(e =>
            Intersects(box, EquipmentCorners(e.Min - padding, e.Max + padding))).Id;
    }

    internal static int CountEquipmentOnLine(VirtualDimension dimension, double position, PlanningOptions options) {
        var line = GetDimensionLine(dimension, position);
        return options.EquipmentBounds.Count(b => Intersects(line, EquipmentCorners(b.Min, b.Max)));
    }

    internal static HashSet<int> GetWallTextConflicts(
        VirtualDimension dimension, IReadOnlyList<Segment2D> contour, PlanningOptions options, ISet<int> adjustInk = null) {
        double gap = options.TextSize * _wallTextGapRatio;
        return new HashSet<int>(GetTextBoxes(dimension, dimension.LinePosition, options)
            .Where(t => {
                var box = adjustInk?.Contains(t.Segment) == true ? GetInkBox(t, options) : t.Corners;
                return contour.Any(edge => Distance(box, [edge.Start, edge.End]) < gap);
            })
            .Select(t => t.Segment));
    }

    internal static int CountGridConflicts(VirtualDimension dimension, PlanningOptions options, bool withGap = false) {
        var parallel = options.GridLines
            .Where(axis => Math.Abs(axis.Direction.Cross(dimension.Direction)) <= _axisTolerance).ToList();
        if(parallel.Count == 0) {
            return 0;
        }
        double gap = withGap ? options.TextSize * _gridPrintGapRatio : 0;
        return GetTextBoxes(dimension, dimension.LinePosition, options)
            .Count(t => CrossesGrid(t, parallel, options, gap));
    }

    internal static int CountOpeningLineConflicts(
        VirtualDimension dimension, IReadOnlyList<VirtualDimension> dimensions, PlanningOptions options) {
        var firstTiers = dimensions.Where(d => d.Kind == "Openings"
            && d.SideSign == dimension.SideSign
            && d.Direction.DistanceTo(dimension.Direction) <= _axisTolerance
            && dimension.Sources.Contains(d.Sources[0])
            && (dimension.LinePosition - d.LinePosition) * d.SideSign > options.CoordinateTolerance).ToList();
        if(firstTiers.Count == 0) {
            return 0;
        }
        double gap = options.TextSize * _openingLineGapRatio;
        var lines = firstTiers.Select(d => GetDimensionLine(d, d.LinePosition)).ToList();
        var upperLine = GetDimensionLine(dimension, dimension.LinePosition);
        return GetTextBoxes(dimension, dimension.LinePosition, options).Select(t => GetInkBox(t, options))
            .Count(ink => lines.Any(line => Distance(ink, line) < gap))
            + firstTiers.SelectMany(d => GetTextBoxes(d, d.LinePosition, options))
                .Count(t => Distance(GetInkBox(t, options), upperLine) < gap);
    }

    private static bool CrossesGrid(TextBox text, IReadOnlyList<Segment2D> axes, PlanningOptions options, double gap) {
        var ink = GetInkBox(text, options);
        return axes.Any(axis => gap > 0
            ? Distance(ink, [axis.Start, axis.End]) <= gap
            : Intersects(ink, [axis.Start, axis.End]));
    }

    private static List<Point2D> GetInkBox(TextBox text, PlanningOptions options) {
        // На экспорте Revit видимые цифры лежат дальше от линии, чем расчётный прямоугольник текста.
        var inkOffset = text.Dimension.Perpendicular * (text.Sign * options.TextSize * _inkOffsetRatio);
        return text.Corners.Select(corner => corner + inkOffset).ToList();
    }

    private static Point2D[] EquipmentCorners(Point2D min, Point2D max) {
        return [min, new Point2D(max.X, min.Y), max, new Point2D(min.X, max.Y)];
    }

    private static bool HasLayoutProblem(
        TextBox text,
        List<VirtualDimension> dimensions,
        Func<IReadOnlyList<Point2D>, bool> fitsRoom,
        PlanningOptions options) {
        return (text.Offset is null && text.Width > text.Value + options.CoordinateTolerance)
               || FindCandidateConflict(text, dimensions, fitsRoom, options) != null;
    }

    /// <summary>
    /// Цепочки с оставшимся неразмещенным текстом. Успешные помещения новый этап не затрагивает.
    /// </summary>
    internal static List<VirtualDimension> GetUnplacedChains(
        List<VirtualDimension> dimensions,
        Func<IReadOnlyList<Point2D>, bool> fitsRoom,
        PlanningOptions options) {
        return dimensions.Where(d => d.Kind == "Chain" && GetTextBoxes(
                d, d.LinePosition, options, -GetTouchTolerance(options)).Any(t =>
                HasLayoutProblem(t, dimensions, fitsRoom, options)))
            .ToList();
    }

    /// <summary>
    /// Тексты в полосе переноса цепочки. Остальные сдвиги фиксированы во всех пробных раскладках.
    /// </summary>
    internal static HashSet<VirtualDimension> GetAffectedDimensions(
        VirtualDimension chain,
        double position,
        List<VirtualDimension> dimensions,
        PlanningOptions options) {
        var points = GetDimensionLine(chain, chain.LinePosition).Concat(GetDimensionLine(chain, position)).ToList();
        double margin = 2 * options.TextSize;
        double minX = points.Min(p => p.X) - margin;
        double maxX = points.Max(p => p.X) + margin;
        double minY = points.Min(p => p.Y) - margin;
        double maxY = points.Max(p => p.Y) + margin;
        bool Overlaps(IReadOnlyList<Point2D> polygon) => polygon.Min(p => p.X) <= maxX
            && polygon.Max(p => p.X) >= minX && polygon.Min(p => p.Y) <= maxY && polygon.Max(p => p.Y) >= minY;
        return new HashSet<VirtualDimension>(dimensions.Where(d => d == chain
            || GetTextBoxes(d, d.LinePosition, options)
                .Any(t => Overlaps(t.Corners) || (t.Leader != null && Overlaps(t.Leader)))));
    }

    /// <summary>
    /// Почему текст сегмента нужно сдвинуть с места по умолчанию: конфликт с чужими размерами глубже допуска
    /// касания (D73) или текст шире сегмента. Null - текст остается на месте.
    /// </summary>
    private static string FindPlacementReason(
        VirtualDimension dimension,
        int segment,
        IReadOnlyCollection<VirtualDimension> dimensions,
        PlanningOptions options) {
        var text = GetTextBox(dimension, segment, dimension.LinePosition, null, -GetTouchTolerance(options), options);
        if(text is null) {
            return null;
        }
        bool wider = text.Width > text.Value + options.CoordinateTolerance;
        return FindTextConflict(text, dimensions, false, options) ?? (wider ? WiderThanSegment : null);
    }

    /// <summary>
    /// Самый дешевый годный кандидат сдвига текста сегмента (D71) при текущих положениях остальных текстов.
    /// </summary>
    private static (TextOffset Offset, bool Crosses) ChooseTextOffset(
        VirtualDimension dimension,
        int segment,
        IReadOnlyCollection<VirtualDimension> dimensions,
        Func<IReadOnlyList<Point2D>, bool> fitsRoom,
        IReadOnlyList<Segment2D> contour,
        PlanningOptions options) {
        double step = options.TextSize * _shiftStepRatio;
        var text = GetTextBox(dimension, segment, dimension.LinePosition, null, 0, options);
        bool wider = text.Width > text.Value + options.CoordinateTolerance;
        var segments = GetTextBoxes(dimension, dimension.LinePosition, options).Select(t => t.Segment).ToList();
        bool first = segment == segments.First();
        bool last = segment == segments.Last();
        TextOffset best = null;
        double bestCost = double.MaxValue;
        bool bestCrosses = false;
        int bestPriority = int.MaxValue;
        // D78: при обходе створки смещаем текст вдоль линии; при смене стороны Revit может пересечь его выноской.
        var openingConflict = FindOpeningConflict(text, options);
        bool keepTextSide = openingConflict != null;
        double towardPivot = 0;
        if(openingConflict?.WindowPivot is Point2D pivot) {
            double middle = (dimension.Anchors[segment].Coordinate + dimension.Anchors[segment + 1].Coordinate) / 2;
            towardPivot = pivot.Dot(dimension.Direction) - middle;
        }
        foreach(var (offset, kindCost) in GetTextOffsets(text, wider, first, last, step, options)) {
            if(keepTextSide && Math.Abs(offset.Across) > _axisTolerance) {
                continue;
            }
            var candidate = GetTextBox(dimension, segment, dimension.LinePosition, offset, step, options);
            if(FindCandidateConflict(candidate, dimensions, fitsRoom, options) != null
               || !ExtensionFitsRoom(text, offset, fitsRoom)) {
                continue;
            }
            var placed = GetTextBox(dimension, segment, dimension.LinePosition, offset, 0, options);
            bool crosses = placed.Leader != null && LeaderCrossesLines(placed, dimensions, options);
            int priority = GetTextOffsetPriority(text, options, wider, offset, crosses, keepTextSide, towardPivot);
            double cost = kindCost
                          + (placed.Leader is null ? 0 : _leaderLengthWeight * (placed.Leader[1] - placed.Leader[0]).Length)
                          + (crosses ? options.TextSize * _leaderCrossPenaltyRatio : 0)
                          + GetNearnessPenalty(placed, dimensions, contour, options);
            if(openingConflict?.WindowPivot != null && offset.Mode == ShiftAlong) {
                cost = Math.Abs(offset.Along);
            }
            if(priority < bestPriority || (priority == bestPriority && cost < bestCost - _axisTolerance)) {
                best = offset;
                bestCost = cost;
                bestCrosses = crosses;
                bestPriority = priority;
            }
        }
        if(best is null && wider && !keepTextSide && dimension.Kind == "Contour" && !dimension.InvolvesInner
           && dimension.Anchors.Count == 2 && step > options.CoordinateTolerance
           && Math.Round(UnitUtilsHelper.ConvertFromInternalValue(text.Value)) < _firstValueWithoutLeaderMm
           && FindTextConflict(text, dimensions, false, options) != null) {
            best = FindDistantExtension(text, dimensions, fitsRoom, options);
        }
        return (best, bestCrosses);
    }

    private static double GetOtherSideOffset(TextBox text, PlanningOptions options) {
        double clearance = options.TextSize * _oppositeSideClearanceRatio;
        return -text.Sign * (2 * options.TextGap + options.TextSize + clearance);
    }

    private static TextOffset FindDistantExtension(
        TextBox text, IReadOnlyCollection<VirtualDimension> dimensions,
        Func<IReadOnlyList<Point2D>, bool> fitsRoom, PlanningOptions options) {
        var dimension = text.Dimension;
        double step = options.TextSize * _shiftStepRatio;
        double start = (text.Value + text.Width) / 2 + options.TextSize * _outsideGapRatio + _farSteps * step;
        double otherSide = GetOtherSideOffset(text, options);
        var others = dimensions.Where(d => d != dimension)
            .SelectMany(d => GetTextBoxes(d, d.LinePosition, options)).ToList();
        for(int i = (int) Math.Floor(start / step) + 1; i <= _extendedShiftSteps; i++) {
            foreach(double along in new[] { i * step, -i * step }) {
                // На дальнем продолжении линии не перекрываем уже расставленные подписи.
                var extension = new[] {
                    ToWorld(dimension, along > 0 ? dimension.Max : dimension.Min, dimension.LinePosition),
                    ToWorld(dimension, (dimension.Min + dimension.Max) / 2 + along
                        + Math.Sign(along) * text.Width / 2, dimension.LinePosition)
                };
                if(!fitsRoom(extension) || others.Any(t => Intersects(extension, t.Corners)
                   || Intersects(extension, GetInkBox(t, options)))) {
                    continue;
                }
                foreach(double across in new[] { 0d, otherSide }) {
                    var offset = new TextOffset(along, across, across == 0 ? ShiftOutside : ShiftOutsideOtherSide);
                    var candidate = GetTextBox(dimension, 0, dimension.LinePosition, offset, step, options);
                    if(FindCandidateConflict(candidate, dimensions, fitsRoom, options) is null
                       && fitsRoom(GetInkBox(candidate, options))
                       && GetEquipmentConflict(candidate, options, adjustInk: true) is null
                       && !CrossesGrid(candidate, options.GridLines, options, options.TextSize * _gridPrintGapRatio)) {
                        return offset;
                    }
                }
            }
        }
        return null;
    }

    private static int GetTextOffsetPriority(
        TextBox text, PlanningOptions options, bool wider, TextOffset offset, bool crosses,
        bool keepTextSide, double towardPivot) {
        // У петли балконной створки символика ближе к стене, поэтому там сначала ищем место для подписи.
        if(Math.Abs(towardPivot) > options.CoordinateTolerance && !wider) {
            return offset.Mode == ShiftAlong && offset.Along * towardPivot > 0 ? 0 : 1;
        }
        if(wider) {
            return 0;
        }
        if(keepTextSide) {
            return offset.Mode == ShiftAlong ? 0 : 1;
        }
        if(text.Sign * offset.Across < 0 || crosses) {
            return 2;
        }
        // Дальний сдвиг вдоль линии может быть менее понятен, чем короткая чистая выноска.
        return offset.Mode == ShiftAlong && Math.Abs(offset.Along) > options.TextSize + _axisTolerance ? 1 : 0;
    }

    /// <summary>
    /// Текст за сегментом на линии (D73): продолжение размерной линии от конца сегмента до текста
    /// не проходит через конструкцию - под стеной или пилоном его не видно. Для остальных сдвигов - true.
    /// </summary>
    private static bool ExtensionFitsRoom(TextBox text, TextOffset offset, Func<IReadOnlyList<Point2D>, bool> fitsRoom) {
        if(offset.Leader || Math.Abs(offset.Along) <= text.Value / 2) {
            return true;
        }
        var dimension = text.Dimension;
        int sign = offset.Along > 0 ? 1 : -1;
        double start = dimension.Anchors[sign > 0 ? text.Segment + 1 : text.Segment].Coordinate;
        double middle = (dimension.Anchors[text.Segment].Coordinate + dimension.Anchors[text.Segment + 1].Coordinate) / 2;
        double near = middle + offset.Along - sign * text.Width / 2;
        // Начало чуть отступает от плоскости привязки: она лежит на контуре
        return fitsRoom([
            ToWorld(dimension, start + sign * _extensionStartOffset, dimension.LinePosition),
            ToWorld(dimension, near, dimension.LinePosition)
        ]);
    }

    // Прямое продолжение идёт от крайней засечки до дальнего края подписи.
    private static Point2D[] GetExtension(TextBox text) {
        var dimension = text.Dimension;
        int sign = Math.Sign(text.Offset.Along);
        double start = dimension.Anchors[sign > 0 ? text.Segment + 1 : text.Segment].Coordinate;
        double end = start + text.Offset.Along + sign * (text.Width - text.Value) / 2;
        return [
            ToWorld(dimension, start + sign * _extensionStartOffset, dimension.LinePosition),
            ToWorld(dimension, end, dimension.LinePosition)
        ];
    }

    private static bool ExtensionBlocked(
        IReadOnlyList<Point2D> extension, IEnumerable<IReadOnlyList<Point2D>> lines,
        IEnumerable<TextBox> labels, PlanningOptions options) {
        // Параллельные линии могут совпасть или расходиться на доли миллиметра.
        // В обоих случаях вынос читается как часть чужой цепочки.
        double tolerance = GetTouchTolerance(options);
        return lines.Any(line => Distance(extension, line) <= tolerance)
               || labels.Any(t => Intersects(extension, t.Corners)
                   || t.Offset?.Mode == ShiftOutside && Distance(extension, GetExtension(t)) <= tolerance
                   || t.Leader != null && (Distance(extension, t.Leader) <= tolerance
                       || Distance(extension, GetPrintedShelf(t)) <= tolerance));
    }

    private static bool SameOffset(TextOffset a, TextOffset b) {
        return a != null && b != null
               && Math.Abs(a.Along - b.Along) < _axisTolerance
               && Math.Abs(a.Across - b.Across) < _axisTolerance
               && a.Leader == b.Leader;
    }

    /// <summary>
    /// Допуск касания текста (D73): линия, зашедшая в оценочный прямоугольник текста не глубже,
    /// конфликтом не считается - ширина текста оценена приближенно.
    /// </summary>
    private static double GetTouchTolerance(PlanningOptions options) {
        return options.TextSize * _touchToleranceRatio;
    }

    /// <summary>
    /// Кандидаты сдвига текста (D68, D70, D71) с ценой вида сдвига. Тексту шире сегмента - только за сегмент
    /// или на выноске. За сегмент - только в сторону свободного конца цепочки (first, last): на линии
    /// соседнего сегмента текст читался бы как его размер. За сегмент и на выноске - и дальше, с шагом сдвига.
    /// Текст, который влезает в сегмент, на выноске может стоять ближе к сегменту (D72).
    /// Размеры от 1000 мм можно двигать только вдоль своего сегмента: Revit может добавить выноску
    /// и при переносе текста за сегмент или на другую сторону линии.
    /// </summary>
    private static IEnumerable<(TextOffset Offset, double Cost)> GetTextOffsets(
        TextBox text,
        bool wider,
        bool first,
        bool last,
        double step,
        PlanningOptions options) {
        double maxAlong = (text.Value - text.Width) / 2;
        if(!wider) {
            for(int k = 1; k * step <= maxAlong + options.CoordinateTolerance; k++) {
                foreach(double along in new[] { k * step, -k * step }) {
                    yield return (new TextOffset(along, 0, ShiftAlong), Math.Abs(along));
                }
            }
        }
        double displayValue = Math.Round(UnitUtilsHelper.ConvertFromInternalValue(text.Value));
        if(displayValue >= _firstValueWithoutLeaderMm) {
            yield break;
        }

        double otherSide = GetOtherSideOffset(text, options);
        double sidePenalty = options.TextSize * _otherSidePenaltyRatio;
        if(!wider) {
            yield return (new TextOffset(0, otherSide, ShiftOtherSide), sidePenalty);
            for(int k = 1; k * step <= maxAlong + options.CoordinateTolerance; k++) {
                foreach(double along in new[] { k * step, -k * step }) {
                    yield return (new TextOffset(along, otherSide, ShiftOtherSide), sidePenalty + Math.Abs(along));
                }
            }
        }
        double outside = text.Value / 2 + options.TextSize * _outsideGapRatio + text.Width / 2;
        foreach(double across in new[] { 0d, otherSide }) {
            foreach(int sign in new[] { 1, -1 }) {
                if(!(sign > 0 ? last : first)) {
                    continue;
                }
                for(int k = 0; k <= _farSteps; k++) {
                    yield return (
                        new TextOffset(sign * (outside + k * step), across, across == 0 ? ShiftOutside : ShiftOutsideOtherSide),
                        options.TextSize * _outsidePenaltyRatio + k * step + (across == 0 ? 0 : sidePenalty));
                }
            }
        }
        // Текст на выноске поднят над текстами соседних сегментов (уровень 1) или еще выше (уровень 2).
        // Текст, который влезает в сегмент, может стоять ближе: центром сразу за вспомогательной линией (D72);
        // текст шире сегмента - целиком за ней
        double leaderNear = wider ? outside : text.Value / 2 + step;
        if(!wider) {
            // Короткая выноска: смещение оставляет её диагональ сбоку от подписи.
            double shortLeaderStart = text.Width / 2 + step;
            double lift = text.Sign * (options.TextSize + step);
            for(double along = shortLeaderStart; along < leaderNear; along += step) {
                foreach(int sign in new[] { 1, -1 }) {
                    yield return (new TextOffset(sign * along, lift, ShiftLeader, true),
                        options.TextSize * _leaderPenaltyRatio);
                }
            }
        }
        int leaderSteps = (int) Math.Round((outside - leaderNear) / step) + _farSteps;
        for(int level = 1; level <= _leaderLevels; level++) {
            double lift = level * text.Sign * (options.TextSize + step);
            string levelName = level == 1 ? "" : $" (уровень {level})";
            foreach(double across in new[] { lift, otherSide - lift }) {
                foreach(int sign in new[] { 1, -1 }) {
                    for(int k = 0; k <= leaderSteps; k++) {
                        yield return (
                            new TextOffset(
                                sign * (leaderNear + k * step),
                                across,
                                (across == lift ? ShiftLeader : ShiftLeaderOtherSide) + levelName,
                                true),
                            options.TextSize * _leaderPenaltyRatio + (across == lift ? 0 : sidePenalty));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Первый конфликт кандидата сдвига: текст и выноска вне помещения, конфликт текста (FindTextConflict),
    /// выноска пересекает тексты. Null, если конфликтов нет. Пересечение выноской линий - не конфликт, а штраф.
    /// </summary>
    private static string FindCandidateConflict(
        TextBox text,
        IReadOnlyCollection<VirtualDimension> dimensions,
        Func<IReadOnlyList<Point2D>, bool> fitsRoom,
        PlanningOptions options) {
        if(text.Offset is { } offset && Math.Abs(offset.Across) > _axisTolerance) {
            double near = options.TextGap + text.Sign * offset.Across;
            double far = near + options.TextSize;
            double clearance = options.TextSize * _oppositeSideClearanceRatio;
            if(near <= _axisTolerance && far > -clearance + _axisTolerance) {
                return $"{TextLine} со своей линией";
            }
        }
        if(!fitsRoom(text.Corners) || (text.Leader != null && !fitsRoom(text.Leader))) {
            return "вне помещения";
        }
        string conflict = FindTextConflict(text, dimensions, true, options);
        if(conflict is null && text.Offset?.Mode == ShiftOutside) {
            var extension = GetExtension(text);
            var others = dimensions.Where(d => d != text.Dimension);
            var lines = others.Select(d => GetDimensionLine(d, d.LinePosition))
                .Concat(others.SelectMany(d => GetWitnessLines(d, d.LinePosition, options).Select(w => w.Line)));
            var labels = others.SelectMany(d => GetTextBoxes(d, d.LinePosition, options));
            if(!fitsRoom(extension) || ExtensionBlocked(extension, lines, labels, options)) {
                return "прямой вынос задевает другую цепочку или выходит за контур";
            }
        }
        if(conflict != null || text.Leader is null) {
            return conflict;
        }
        foreach(var other in dimensions) {
            bool own = other == text.Dimension;
            if(GetTextBoxes(other, other.LinePosition, options)
               .Any(o => !(own && o.Segment == text.Segment) && Intersects(text.Leader, o.Corners))) {
                return $"выноска/текст с размером {Names(other)}";
            }
        }
        return null;
    }

    /// <summary>
    /// Выноска пересекает размерную или вспомогательную линию другого размера.
    /// Своя размерная линия - начало выноски, своя вспомогательная линия пересекается неизбежно.
    /// </summary>
    private static bool LeaderCrossesLines(TextBox text, IEnumerable<VirtualDimension> dimensions, PlanningOptions options) {
        return dimensions.Where(d => d != text.Dimension).Any(other =>
            Intersects(text.Leader, GetDimensionLine(other, other.LinePosition))
            || GetWitnessLines(other, other.LinePosition, options).Any(w => Intersects(text.Leader, w.Line)));
    }

    /// <summary>
    /// Штраф за близость текста к соседям (D71). Базовый зазор равен высоте текста.
    /// Для чужих размерных линий предпочтительный зазор увеличен на 15%.
    /// </summary>
    private static double GetNearnessPenalty(
        TextBox text,
        IEnumerable<VirtualDimension> dimensions,
        IReadOnlyList<Segment2D> contour,
        PlanningOptions options) {
        double clearance = options.TextSize;
        double penalty = 0;
        void Add(IReadOnlyList<Point2D> neighbor, double clearanceRatio = 1) {
            double distance = Distance(text.Corners, neighbor);
            double preferredClearance = clearance * clearanceRatio;
            if(distance < preferredClearance) {
                penalty += _nearnessWeight * (preferredClearance - distance);
            }
        }
        foreach(var other in dimensions) {
            bool own = other == text.Dimension;
            foreach(var otherText in GetTextBoxes(other, other.LinePosition, options)
                        .Where(o => !(own && o.Segment == text.Segment))) {
                Add(otherText.Corners);
                if(otherText.Leader != null) {
                    Add(otherText.Leader);
                }
            }
            if(own) {
                continue;
            }
            Add(GetDimensionLine(other, other.LinePosition), _dimensionLineClearanceRatio);
            foreach(var witness in GetWitnessLines(other, other.LinePosition, options)) {
                Add(witness.Line);
            }
        }
        foreach(var segment in contour) {
            Add([segment.Start, segment.End]);
        }
        foreach(var wall in options.IgnoredWallStrips.Values) {
            Add(wall);
        }
        foreach(var door in options.DoorLeaves) {
            Add(door.Corners);
        }
        foreach(var arc in options.DoorOpeningArcs) {
            double distance = DistanceToDoorArc(text.Corners, arc, clearance);
            if(distance < clearance) {
                penalty += _nearnessWeight * (clearance - distance);
            }
        }
        return penalty;
    }

    /// <summary>
    /// Расстояние между выпуклыми многоугольниками или отрезками; 0, если пересекаются.
    /// </summary>
    private static double Distance(IReadOnlyList<Point2D> a, IReadOnlyList<Point2D> b) {
        if(Intersects(a, b)) {
            return 0;
        }
        double distance = double.MaxValue;
        for(int i = 0; i < (a.Count > 2 ? a.Count : 1); i++) {
            for(int j = 0; j < (b.Count > 2 ? b.Count : 1); j++) {
                distance = Math.Min(
                    distance,
                    SegmentDistance(a[i], a[(i + 1) % a.Count], b[j], b[(j + 1) % b.Count]));
            }
        }
        return distance;
    }

    private static double SegmentDistance(Point2D a, Point2D b, Point2D c, Point2D d) {
        double d1 = (b - a).Cross(c - a);
        double d2 = (b - a).Cross(d - a);
        double d3 = (d - c).Cross(a - c);
        double d4 = (d - c).Cross(b - c);
        if(d1 * d2 < 0 && d3 * d4 < 0) {
            return 0;
        }
        return Math.Min(
            Math.Min(PointSegmentDistance(a, c, d), PointSegmentDistance(b, c, d)),
            Math.Min(PointSegmentDistance(c, a, b), PointSegmentDistance(d, a, b)));
    }

    private static double PointSegmentDistance(Point2D point, Point2D start, Point2D end) {
        var segment = end - start;
        double lengthSquared = segment.Dot(segment);
        double t = lengthSquared <= 0 ? 0 : Math.Max(0, Math.Min(1, (point - start).Dot(segment) / lengthSquared));
        return (point - start - segment * t).Length;
    }

    /// <summary>
    /// Первый конфликт текста с текстами, размерными и вспомогательными линиями размеров.
    /// Со своим размером (includeOwn) - только с его другими текстами и вспомогательными линиями.
    /// </summary>
    private static string FindTextConflict(
        TextBox text,
        IEnumerable<VirtualDimension> dimensions,
        bool includeOwn,
        PlanningOptions options,
        Func<VirtualDimension, PlanningOptions> getOtherOptions = null) {
        string obstacleConflict = FindBeaconWallConflict(text, options) ?? FindOpeningConflict(text, options)?.Message;
        if(obstacleConflict != null) {
            return obstacleConflict;
        }
        foreach(var other in dimensions) {
            bool own = other == text.Dimension;
            if(own && !includeOwn) {
                continue;
            }
            var otherOptions = getOtherOptions?.Invoke(other) ?? options;
            var otherTexts = GetTextBoxes(other, other.LinePosition, otherOptions)
                .Where(o => !(own && o.Segment == text.Segment))
                .ToList();
            var otherText = otherTexts.FirstOrDefault(o => Intersects(text.Corners, o.Corners));
            if(otherText != null) {
                return $"{TextText} с {Describe(otherText)}";
            }
            var otherLeader = otherTexts.FirstOrDefault(o => o.Leader != null && Intersects(text.Corners, o.Leader));
            if(otherLeader != null) {
                return $"текст/выноска {Describe(otherLeader)}";
            }
            if(!own && Intersects(text.Corners, GetDimensionLine(other, other.LinePosition))) {
                return $"{TextLine} с размером {Names(other)}";
            }
            var witness = GetWitnessLines(other, other.LinePosition, otherOptions)
                .FirstOrDefault(w => Intersects(text.Corners, w.Line));
            if(witness.Line != null) {
                return $"{TextWitness} с размером {Names(other)} у {witness.Element}";
            }
        }
        return null;
    }

    private static string FindBeaconWallConflict(TextBox text, PlanningOptions options) {
        foreach(var wall in options.IgnoredWallStrips) {
            if(Intersects(text.Corners, wall.Value)) {
                return $"{TextBeaconWall} {wall.Key}";
            }
        }
        return null;
    }

    private static (string Kind, string Message, Point2D? WindowPivot)? FindOpeningConflict(
        TextBox text, PlanningOptions options) {
        double clearance = options.DoorTextClearance;
        var door = options.DoorLeaves.FirstOrDefault(d => Distance(text.Corners, d.Corners) <= clearance);
        if(door != null) {
            return (TextDoor, $"{TextDoor} {door.DoorId} (с учетом запаса)", null);
        }
        var arc = options.DoorOpeningArcs
            .FirstOrDefault(a => {
                double gap = a.IsWindow ? options.TextSize * _windowSwingClearanceRatio : clearance;
                return DistanceToDoorArc(text.Corners, a, gap) <= gap;
            });
        if(arc is null) {
            return null;
        }
        string kind = arc.IsWindow ? TextWindowSwing : TextDoorArc;
        return (kind, $"{kind} {arc.DoorId} (с учетом запаса)", arc.WindowPivot);
    }

    private static double DistanceToDoorArc(
        IReadOnlyList<Point2D> corners, DoorOpeningArcObstacle arc, double limit) {
        // Отсев далеких дуг: затем считаем расстояние до самой ломаной, не до ее области или хорды.
        double dx = Math.Max(0, Math.Max(arc.Min.X - corners.Max(p => p.X), corners.Min(p => p.X) - arc.Max.X));
        double dy = Math.Max(0, Math.Max(arc.Min.Y - corners.Max(p => p.Y), corners.Min(p => p.Y) - arc.Max.Y));
        if(dx * dx + dy * dy > limit * limit) {
            return double.MaxValue;
        }
        double result = double.MaxValue;
        foreach(var segment in arc.Segments) {
            result = Math.Min(result, Distance(corners, new[] { segment.Start, segment.End }));
            if(result <= _axisTolerance) {
                break;
            }
        }
        return result;
    }

    private static IEnumerable<TextBox> GetTextBoxes(
        VirtualDimension dimension,
        double position,
        PlanningOptions options,
        double margin = 0) {
        for(int i = 0; i + 1 < dimension.Anchors.Count; i++) {
            var offset = dimension.TextOffsets.TryGetValue(i, out var value) ? value : null;
            var text = GetTextBox(dimension, i, position, offset, margin, options);
            if(text != null) {
                yield return text;
            }
        }
    }

    /// <summary>
    /// Прямоугольник текста сегмента segment со сдвигом offset, расширенный вдоль на margin.
    /// Null для сегмента нулевой длины.
    /// </summary>
    private static TextBox GetTextBox(
        VirtualDimension dimension,
        int segment,
        double position,
        TextOffset offset,
        double margin,
        PlanningOptions options) {
        int textSign = DimensionTextHelper.GetTextSide(dimension.Direction).Dot(dimension.Perpendicular) > 0 ? 1 : -1;
        // Прямоугольник ужат на допуск: касание текста и линии конфликтом не считается
        double tolerance = options.CoordinateTolerance;
        double across = offset?.Across ?? 0;
        double near = position + textSign * options.TextGap + across;
        double far = position + textSign * (options.TextGap + options.TextSize) + across;
        double from = Math.Min(near, far) + tolerance;
        double to = Math.Max(near, far) - tolerance;
        double start = dimension.Anchors[segment].Coordinate;
        double end = dimension.Anchors[segment + 1].Coordinate;
        double value = end - start;
        if(value <= tolerance) {
            return null;
        }
        double width = DimensionTextHelper.EstimateTextWidth(value, options.TextSize, options.TextWidthScale);
        double middle = (start + end) / 2;
        double along = offset?.Along ?? 0;
        double center = middle + along;
        double half = Math.Max(0, width / 2 - tolerance) + margin;
        // Выноска: от середины сегмента на линии к ближнему нижнему углу текста
        double textHalf = half - margin;
        var leader = offset?.Leader == true
            ? new List<Point2D> {
                ToWorld(dimension, middle, position),
                ToWorld(
                    dimension,
                    along > 0 ? center - textHalf : center + textHalf,
                    dimension.WallThicknessSegment == segment
                        ? position + across
                        : Math.Abs(from - position) < Math.Abs(to - position) ? from : to)
            }
            : null;
        return new TextBox(dimension, segment, textSign, offset, value, width, [
            ToWorld(dimension, center - half, from),
            ToWorld(dimension, center + half, from),
            ToWorld(dimension, center + half, to),
            ToWorld(dimension, center - half, to)
        ], leader);
    }

    private static List<Point2D> GetDimensionLine(VirtualDimension dimension, double position) {
        return [
            ToWorld(dimension, dimension.Min, position),
            ToWorld(dimension, dimension.Max, position)
        ];
    }

    /// <summary>
    /// Вспомогательные линии: от ближайшего края элемента привязки до размерной линии.
    /// </summary>
    private static IEnumerable<(List<Point2D> Line, string Element)> GetWitnessLines(
        VirtualDimension dimension,
        double position,
        PlanningOptions options) {
        foreach(var anchor in dimension.Anchors) {
            if(anchor.WitnessLength(position) <= options.CoordinateTolerance) {
                continue;
            }
            double from = position < anchor.ExtentMin ? anchor.ExtentMin : anchor.ExtentMax;
            yield return (new List<Point2D> {
                ToWorld(dimension, anchor.Coordinate, from),
                ToWorld(dimension, anchor.Coordinate, position)
            }, $"{anchor.LoopIndex}:{anchor.ElementIndex}");
        }
    }

    /// <summary>
    /// Точка плана по координате вдоль размера и положению по оси Perpendicular.
    /// </summary>
    private static Point2D ToWorld(VirtualDimension dimension, double along, double across) {
        return dimension.Direction * along + dimension.Perpendicular * across;
    }

    /// <summary>
    /// Пересечение выпуклых многоугольников (отрезок - многоугольник из двух точек) по разделяющей оси.
    /// </summary>
    private static bool Intersects(IReadOnlyList<Point2D> a, IReadOnlyList<Point2D> b) {
        return !HasSeparatingAxis(a, b) && !HasSeparatingAxis(b, a);
    }

    private static bool HasSeparatingAxis(IReadOnlyList<Point2D> polygon, IReadOnlyList<Point2D> other) {
        for(int i = 0; i < polygon.Count; i++) {
            var edge = polygon[(i + 1) % polygon.Count] - polygon[i];
            if(edge.Length < _axisTolerance) {
                continue;
            }
            var axis = edge.PerpendicularLeft();
            double minA = polygon.Min(p => p.Dot(axis));
            double maxA = polygon.Max(p => p.Dot(axis));
            double minB = other.Min(p => p.Dot(axis));
            double maxB = other.Max(p => p.Dot(axis));
            if(maxA <= minB || maxB <= minA) {
                return true;
            }
        }
        return false;
    }

    private static string Describe(TextBox text) {
        return $"размер {Names(text.Dimension)} сегмент {Mm(text.Value)}";
    }

    private static string Names(VirtualDimension dimension) {
        return "[" + string.Join(", ", dimension.Sources) + "]";
    }

    private static string Mm(double feet) {
        return UnitUtilsHelper.ConvertFromInternalValue(feet).ToString("0.#");
    }

    /// <summary>
    /// Текст, который нужно сдвинуть, и выбранный для него сдвиг (D73).
    /// </summary>
    private class TextTarget {
        public TextTarget(VirtualDimension dimension, int segment, string reason) {
            Dimension = dimension;
            Segment = segment;
            Reason = reason;
        }

        public VirtualDimension Dimension { get; }
        public int Segment { get; }
        public string Reason { get; }
        public TextOffset Offset { get; set; }
        public bool Crosses { get; set; }

        /// <summary>
        /// Конфликт ушел после сдвига соседей: текст остается на месте.
        /// </summary>
        public bool Restored { get; set; }
    }

    private class TextBox {
        public TextBox(
            VirtualDimension dimension,
            int segment,
            int sign,
            TextOffset offset,
            double value,
            double width,
            List<Point2D> corners,
            List<Point2D> leader) {
            Dimension = dimension;
            Segment = segment;
            Sign = sign;
            Offset = offset;
            Value = value;
            Width = width;
            Corners = corners;
            Leader = leader;
        }

        public VirtualDimension Dimension { get; }

        public int Segment { get; }

        /// <summary>
        /// Сторона текста по умолчанию по оси Perpendicular размера: 1 или -1.
        /// </summary>
        public int Sign { get; }

        /// <summary>
        /// Сдвиг текста (D68); null - текст на месте Revit по умолчанию.
        /// </summary>
        public TextOffset Offset { get; }

        /// <summary>
        /// Значение сегмента, футы.
        /// </summary>
        public double Value { get; }

        /// <summary>
        /// Оценка ширины текста, футы.
        /// </summary>
        public double Width { get; }

        public List<Point2D> Corners { get; }

        /// <summary>
        /// Выноска текста (D70): отрезок от размерной линии до текста; null - без выноски.
        /// </summary>
        public List<Point2D> Leader { get; }
    }
}

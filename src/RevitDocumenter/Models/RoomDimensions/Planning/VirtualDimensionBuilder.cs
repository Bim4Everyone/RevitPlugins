using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitDocumenter.Models.Dimensions.DimensionServices;
using RevitDocumenter.Models.RoomDimensions.Geometry;

namespace RevitDocumenter.Models.RoomDimensions.Planning;

/// <summary>
/// Создает размеры в модели по виртуальным размерам и сверяет значения сегментов с ожидаемыми.
/// </summary>
internal class VirtualDimensionBuilder {
    // Допуск сравнения значения сегмента с ожидаемым, мм
    private const double _valueToleranceMm = 1.0;

    private readonly DimensionCreator _dimensionCreator;

    public VirtualDimensionBuilder(DimensionCreator dimensionCreator) {
        _dimensionCreator = dimensionCreator.ThrowIfNull();
    }

    internal bool TryCreateWallThickness(Document document, VirtualDimension dimension, DimensionType dimensionType) {
        if(dimension.WallThicknessSegment is not int segment
           || !dimension.TextOffsets.TryGetValue(segment, out var offset)) {
            return false;
        }
        bool standard = offset.Mode == TextConflictCounter.ShiftStandard && !offset.Leader
                        && offset.Along == 0 && offset.Across == 0;
        bool direct = offset.Mode == TextConflictCounter.ShiftOutside && !offset.Leader
                      && offset.Across == 0 && dimension.CanExtendThickness(segment, Math.Sign(offset.Along));
        if(!offset.Leader && !direct && !standard) {
            return false;
        }
        dimension.TextIssues.Clear();
        dimension.ActualWallThicknessHasLeader = null;
        dimension.ActualWallThicknessTextPosition = null;
        dimension.ActualWallThicknessLeaderEnd = null;
        dimension.Error = null;
        dimension.DimensionId = null;
        bool accepted = TryApplyLayout(document, () => {
            Create(dimension, dimensionType);
            return dimension.Status == "Ok" && dimension.TextIssues.Count == 0;
        });
        if(!accepted) {
            dimension.DimensionId = null;
            dimension.ActualSegmentsMm.Clear();
            dimension.ActualWallThicknessHasLeader = null;
            dimension.ActualWallThicknessTextPosition = null;
            dimension.ActualWallThicknessLeaderEnd = null;
            if(dimension.Status == "Ok") {
                dimension.Status = "RolledBack";
            }
        }
        return accepted;
    }

    internal bool TryCreateVertical(
        Document document, VirtualDimension dimension, DimensionType dimensionType, double originalLength) {
        // Пробный размер живёт на копии плана. При откате исходный создастся штатно по рёбрам.
        return TryApplyLayout(document, () => {
            Create(dimension, dimensionType);
            if(dimension.Status != "Ok" || dimension.TextIssues.Count != 0
               || document.GetElement(dimension.DimensionId) is not Dimension created) {
                return false;
            }

            document.Regenerate();
            using var curve = created.Curve;
            if(curve is not Line line || created.Value is not double value
               || created.Origin is not XYZ origin || created.TextPosition is not XYZ text) {
                return false;
            }
            var view = document.ActiveView;
            double actualMm = UnitUtilsHelper.ConvertFromInternalValue(value);
            double originalMm = UnitUtilsHelper.ConvertFromInternalValue(originalLength);
            return Math.Abs(actualMm - originalMm) <= 0.1 && Math.Round(actualMm) == Math.Round(originalMm)
                   && line.Direction.CrossProduct(view.UpDirection).GetLength() <= 1e-6
                   && (text - origin).DotProduct(view.RightDirection) < 0;
        });
    }

    internal bool TryCreateShiftedContour(
        Document document, VirtualDimension dimension, DimensionType dimensionType,
        (VirtualDimension Dimension, int Segment, TextOffset Previous)? neighbor) {
        int issueCount = dimension.TextIssues.Count;
        if(TryApplyLayout(document, CreateAndMoveNeighbor)) {
            return true;
        }
        dimension.Status = null;
        dimension.Error = null;
        dimension.DimensionId = null;
        dimension.ActualSegmentsMm.Clear();
        dimension.TextIssues.RemoveRange(issueCount, dimension.TextIssues.Count - issueCount);
        return false;

        bool CreateAndMoveNeighbor() {
            Create(dimension, dimensionType);
            if(dimension.Status != "Ok" || dimension.TextIssues.Count != issueCount) {
                return false;
            }
            if(neighbor is not { } change || change.Dimension.Status is null) {
                return true;
            }
            double shift = change.Dimension.TextOffsets[change.Segment].Along - (change.Previous?.Along ?? 0);
            return TryMoveCreatedText(document, change.Dimension, change.Segment, shift);
        }
    }

    internal bool TryCreateChainPair(
        Document document, VirtualDimension first, VirtualDimension second, DimensionType dimensionType) {
        // При отказе любой цепочки откатываем обе. В исходном плане ещё нет результатов пробного создания.
        return TryApplyLayout(document, () => TryCreate(first) && TryCreate(second));

        bool TryCreate(VirtualDimension chain) {
            Create(chain, dimensionType);
            return chain.Status == "Ok" && chain.TextIssues.Count == 0;
        }
    }

    internal static bool TryShiftChainText(Document document, VirtualDimension chain, int segment, double shift) {
        return TryApplyLayout(document, () => TryMoveCreatedText(document, chain, segment, shift));
    }

    internal static bool TryShiftThicknessLeader(
        Document document, VirtualDimension dimension, int index, double across) {
        return TryMoveThicknessLeader(document, dimension, index, dimension.Perpendicular * across);
    }

    internal static bool TryMoveThicknessLeader(
        Document document, VirtualDimension dimension, int index, Point2D delta) {
        if(dimension.DimensionId is null || document.GetElement(dimension.DimensionId) is not Dimension created
           || index < 0 || index >= Math.Max(1, created.NumberOfSegments) || dimension.WallThicknessSegment != index
           || !dimension.TextOffsets.TryGetValue(index, out var current)) {
            return false;
        }
        bool standard = current.Mode == TextConflictCounter.ShiftStandard && !current.Leader;
        if((!standard && !current.Leader) || created.HasLeader != current.Leader) {
            return false;
        }
        Point2D actualText = default;
        Point2D actualEnd = default;
        bool moved = TryApplyLayout(document, () => {
            var segment = created.NumberOfSegments <= 1 ? null : created.Segments.get_Item(index);
            var original = segment is null ? created.TextPosition : segment.TextPosition;
            if(original is null) {
                return false;
            }
            // У стандартного текста Revit мог сам сместить точку вдоль линии ещё до включения выноски.
            var shift = new XYZ(delta.X, delta.Y, 0);
            var target = standard ? ThicknessTarget(dimension, index, original, shift) : original + shift;
            if(standard) {
                created.HasLeader = true;
                document.Regenerate();
                if(!created.HasLeader) {
                    return false;
                }
            }
            if(segment is null) {
                created.TextPosition = target;
            } else {
                segment.TextPosition = target;
            }
            document.Regenerate();
            var position = segment is null ? created.TextPosition : segment.TextPosition;
            if(!created.HasLeader || !MatchesPosition(position, target)) {
                return false;
            }
            var end = segment is null ? created.LeaderEndPosition : segment.LeaderEndPosition;
            if(end is null) {
                return false;
            }
            actualText = new Point2D(position.X, position.Y);
            actualEnd = new Point2D(end.X, end.Y);
            return dimension.ValidateThicknessBend?.Invoke(actualEnd) != false;
        });
        if(moved) {
            dimension.ActualWallThicknessTextPosition = actualText;
            dimension.ActualWallThicknessLeaderEnd = actualEnd;
            dimension.ActualWallThicknessHasLeader = true;
        }
        return moved;
    }

    public void Create(VirtualDimension dimension, DimensionType dimensionType) {
        dimension.ThrowIfNull();
        dimensionType.ThrowIfNull();

        try {
            using var line = CreateLine(dimension);
            using var references = new ReferenceArray();
            foreach(var anchor in dimension.Anchors) {
                references.Append(anchor.Reference);
            }
            var created = _dimensionCreator.Create(line, references, dimensionType);
            if(created is null) {
                dimension.Status = "NullDimension";
                return;
            }
            dimension.DimensionId = created.Id;
            dimension.ActualSegmentsMm = GetSegmentValues(created)
                .Select(v => v.HasValue ? UnitUtilsHelper.ConvertFromInternalValue(v.Value) : (double?) null)
                .ToList();

            var expected = dimension.ExpectedSegments
                .Select(UnitUtilsHelper.ConvertFromInternalValue)
                .ToList();
            bool matches = expected.Count == dimension.ActualSegmentsMm.Count
                           && expected.Zip(dimension.ActualSegmentsMm, (e, a) => a.HasValue
                                                                                && Math.Abs(a.Value - e) <= _valueToleranceMm)
                               .All(ok => ok);
            dimension.Status = matches ? "Ok" : "ValueMismatch";
            if(dimension.WallThicknessSegment is int thicknessSegment) {
                var thicknessOffset = dimension.TextOffsets[thicknessSegment];
                bool standardText = thicknessOffset.Mode == TextConflictCounter.ShiftStandard && !thicknessOffset.Leader;
                // HasLeader общий для цепочки. Нельзя отключать выноску, нужную соседу.
                if(standardText && dimension.TextOffsets.Any(p => p.Key != thicknessSegment
                    && (p.Value.Leader || p.Value.Mode == TextConflictCounter.ShiftOutside))) {
                    dimension.TextIssues.Add("Соседнему сегменту нужна выноска при стандартном тексте толщины");
                    return;
                }
                created.HasLeader = !standardText;
                var standardChainTargets = standardText ? new Dictionary<int, XYZ>() : null;
                var target = ApplyTextOffsets(created, dimension, standardChainTargets);
                created.Document.Regenerate();
                var segment = created.NumberOfSegments <= 1 ? null : created.Segments.get_Item(thicknessSegment);
                var position = segment is null ? created.TextPosition : segment.TextPosition;
                if(position is not null) {
                    dimension.ActualWallThicknessTextPosition = new Point2D(position.X, position.Y);
                }
                dimension.ActualWallThicknessHasLeader = created.HasLeader;
                if(standardText) {
                    dimension.ActualWallThicknessLeaderEnd = null;
                    if(created.HasLeader || !MatchesPosition(position, target)) {
                        dimension.TextIssues.Add("Revit изменил стандартное положение текста толщины стены");
                    }
                    foreach(var pair in standardChainTargets) {
                        if(!MatchesPosition(created.Segments.get_Item(pair.Key).TextPosition, pair.Value)) {
                            dimension.TextIssues.Add($"Revit изменил положение текста сегмента {pair.Key}");
                        }
                    }
                    return;
                }
                if(!created.HasLeader || !MatchesPosition(position, target)) {
                    dimension.TextIssues.Add("Revit изменил вынос текста толщины стены");
                    return;
                }
                if(!thicknessOffset.Leader) {
                    return;
                }
                var leaderEnd = segment is null ? created.LeaderEndPosition : segment.LeaderEndPosition;
                if(leaderEnd is null) {
                    dimension.TextIssues.Add("Revit не включил выноску толщины стены");
                } else {
                    var bend = new Point2D(leaderEnd.X, leaderEnd.Y);
                    if(dimension.ValidateThicknessBend?.Invoke(bend) == false) {
                        dimension.TextIssues.Add("Недопустимая геометрия фактической выноски толщины стены");
                    }
                    dimension.ActualWallThicknessLeaderEnd = bend;
                }
            } else if(dimension.TextOffsets.Count > 0) {
                bool extend = dimension.TextOffsets.Values.Any(o => o.Mode == TextConflictCounter.ShiftOutside);
                if(extend && !created.HasLeader) {
                    created.HasLeader = true;
                }
                ApplyTextOffsets(created, dimension);
                if(extend) {
                    created.Document.Regenerate();
                    if(!created.HasLeader) {
                        dimension.TextIssues.Add("Revit отключил прямую выноску за сегментом");
                    }
                }
            }
        } catch(Exception ex) {
            dimension.Status = "Exception";
            dimension.Error = $"{ex.GetType().Name}: {ex.Message}";
        }
    }

    /// <summary>
    /// Сдвигает тексты сегментов и возвращает заданную позицию текста толщины для сверки с Revit.
    /// </summary>
    private static XYZ ApplyTextOffsets(Dimension created, VirtualDimension dimension,
        Dictionary<int, XYZ> standardChainTargets = null) {
        XYZ thicknessTarget = null;
        // Положение текста по умолчанию Revit считает при регенерации
        created.Document.Regenerate();
        if(standardChainTargets != null) {
            int index = dimension.WallThicknessSegment.Value;
            thicknessTarget = created.NumberOfSegments <= 1
                ? created.TextPosition : created.Segments.get_Item(index).TextPosition;
        }
        foreach(var pair in dimension.TextOffsets) {
            if(standardChainTargets != null && pair.Key == dimension.WallThicknessSegment) {
                continue;
            }
            var shift = dimension.Direction * pair.Value.Along + dimension.Perpendicular * pair.Value.Across;
            var delta = new XYZ(shift.X, shift.Y, 0);
            try {
                if(created.NumberOfSegments <= 1) {
                    created.TextPosition = MoveText(created.TextPosition);
                } else if(pair.Key < created.Segments.Size) {
                    var segment = created.Segments.get_Item(pair.Key);
                    segment.TextPosition = MoveText(segment.TextPosition);
                } else {
                    dimension.TextIssues.Add($"текст сегмента {pair.Key} не сдвинут: нет сегмента");
                }
            } catch(Exception ex) {
                dimension.TextIssues.Add($"текст сегмента {pair.Key} не сдвинут: {ex.GetType().Name}");
            }

            XYZ MoveText(XYZ original) {
                if(dimension.WallThicknessSegment != pair.Key) {
                    var target = original + delta;
                    standardChainTargets?.Add(pair.Key, target);
                    return target;
                }
                thicknessTarget = ThicknessTarget(dimension, pair.Key, original, delta);
                return thicknessTarget;
            }
        }
        return thicknessTarget;
    }

    private static XYZ ThicknessTarget(VirtualDimension dimension, int index, XYZ original, XYZ shift) {
        double middle = (dimension.Anchors[index].Coordinate + dimension.Anchors[index + 1].Coordinate) / 2;
        double along = new Point2D(original.X, original.Y).Dot(dimension.Direction);
        var correction = dimension.Direction * (middle - along);
        return original + shift + new XYZ(correction.X, correction.Y, 0);
    }

    private static bool MatchesPosition(XYZ position, XYZ target) {
        return position != null && target != null
               && UnitUtilsHelper.ConvertFromInternalValue(position.DistanceTo(target)) <= _valueToleranceMm;
    }

    private static bool TryApplyLayout(Document document, Func<bool> apply) {
        using var transaction = new SubTransaction(document);
        transaction.Start();
        try {
            if(apply() && transaction.Commit() == TransactionStatus.Committed) {
                return true;
            }
        } catch(Autodesk.Revit.Exceptions.ApplicationException ex) when(
            ex is Autodesk.Revit.Exceptions.ArgumentException or Autodesk.Revit.Exceptions.InvalidOperationException
            || ex.GetType() == typeof(Autodesk.Revit.Exceptions.ApplicationException)) {
            // Если Revit отклонил сдвиг, сохраняем исходное размещение.
        }
        if(transaction.GetStatus() == TransactionStatus.Started) {
            transaction.RollBack();
        }
        return false;
    }

    private static bool TryMoveCreatedText(Document document, VirtualDimension dimension, int index, double along) {
        if(dimension.DimensionId is null || document.GetElement(dimension.DimensionId) is not Dimension created) {
            return false;
        }

        // У уже созданного размера исходный сдвиг применён. Добавляем только разницу вдоль сегмента.
        var shift = dimension.Direction * along;
        var delta = new XYZ(shift.X, shift.Y, 0);
        if(created.NumberOfSegments <= 1) {
            var position = created.TextPosition;
            if(position is null) {
                return false;
            }
            created.TextPosition = position + delta;
        } else if(index < created.Segments.Size) {
            var segment = created.Segments.get_Item(index);
            var position = segment.TextPosition;
            if(position is null) {
                return false;
            }
            segment.TextPosition = position + delta;
        } else {
            return false;
        }
        return true;
    }

    internal static Line CreateLine(VirtualDimension dimension) {
        XYZ PointAt(double coordinate) {
            var point = dimension.Direction * coordinate + dimension.Perpendicular * dimension.LinePosition;
            return new XYZ(point.X, point.Y, dimension.Z);
        }
        return Line.CreateBound(PointAt(dimension.Min), PointAt(dimension.Max));
    }

    internal static List<double?> GetSegmentValues(Dimension dimension) {
        if(dimension.NumberOfSegments <= 1) {
            return [dimension.Value];
        }
        var values = new List<double?>();
        foreach(DimensionSegment segment in dimension.Segments) {
            values.Add(segment.Value);
        }
        return values;
    }
}

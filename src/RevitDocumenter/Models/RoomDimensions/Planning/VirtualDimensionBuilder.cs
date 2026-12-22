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
           || !dimension.TextOffsets.TryGetValue(segment, out var offset)
           || !offset.Leader && (offset.Mode != TextConflictCounter.ShiftOutside || offset.Across != 0
                                 || !dimension.CanExtendThickness(segment, Math.Sign(offset.Along)))) {
            return false;
        }
        dimension.TextIssues.Clear();
        dimension.ActualWallThicknessHasLeader = null;
        dimension.ActualWallThicknessTextPosition = null;
        dimension.ActualWallThicknessLeaderEnd = null;
        dimension.Error = null;
        dimension.DimensionId = null;
        return TryApplyLayout(document, () => {
            Create(dimension, dimensionType);
            return dimension.Status == "Ok" && dimension.TextIssues.Count == 0;
        });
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
           || index >= Math.Max(1, created.NumberOfSegments) || !created.HasLeader) {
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
            var target = original + new XYZ(delta.X, delta.Y, 0);
            if(segment is null) {
                created.TextPosition = target;
            } else {
                segment.TextPosition = target;
            }
            document.Regenerate();
            var position = segment is null ? created.TextPosition : segment.TextPosition;
            var end = segment is null ? created.LeaderEndPosition : segment.LeaderEndPosition;
            if(!created.HasLeader || end is null || position is null
               || UnitUtilsHelper.ConvertFromInternalValue(position.DistanceTo(target)) > _valueToleranceMm) {
                return false;
            }
            actualText = new Point2D(position.X, position.Y);
            actualEnd = new Point2D(end.X, end.Y);
            return true;
        });
        if(moved) {
            dimension.ActualWallThicknessTextPosition = actualText;
            dimension.ActualWallThicknessLeaderEnd = actualEnd;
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
                // Прямому продолжению тоже нужна выноска Revit, иначе за засечкой останутся только цифры.
                created.HasLeader = true;
                var target = ApplyTextOffsets(created, dimension);
                created.Document.Regenerate();
                var segment = created.NumberOfSegments <= 1 ? null : created.Segments.get_Item(thicknessSegment);
                var position = segment is null ? created.TextPosition : segment.TextPosition;
                dimension.ActualWallThicknessTextPosition = new Point2D(position.X, position.Y);
                dimension.ActualWallThicknessHasLeader = created.HasLeader;
                if(!dimension.TextOffsets[thicknessSegment].Leader) {
                    if(!created.HasLeader || target is null
                       || UnitUtilsHelper.ConvertFromInternalValue(position.DistanceTo(target)) > _valueToleranceMm) {
                        dimension.TextIssues.Add("Revit изменил прямой вынос текста толщины стены");
                    }
                    return;
                }
                var leaderEnd = segment is null ? created.LeaderEndPosition : segment.LeaderEndPosition;
                if(!created.HasLeader || leaderEnd is null) {
                    dimension.TextIssues.Add("Revit не включил выноску толщины стены");
                } else {
                    dimension.ActualWallThicknessLeaderEnd = new Point2D(leaderEnd.X, leaderEnd.Y);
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
    private static XYZ ApplyTextOffsets(Dimension created, VirtualDimension dimension) {
        XYZ thicknessTarget = null;
        // Положение текста по умолчанию Revit считает при регенерации
        created.Document.Regenerate();
        foreach(var pair in dimension.TextOffsets) {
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
                    return original + delta;
                }
                // У короткого размера исходный текст Revit может уже быть сдвинут вдоль линии.
                double middle = (dimension.Anchors[pair.Key].Coordinate + dimension.Anchors[pair.Key + 1].Coordinate) / 2;
                double along = new Point2D(original.X, original.Y).Dot(dimension.Direction);
                var correction = dimension.Direction * (middle - along);
                thicknessTarget = original + delta + new XYZ(correction.X, correction.Y, 0);
                return thicknessTarget;
            }
        }
        return thicknessTarget;
    }

    private static bool TryApplyLayout(Document document, Func<bool> apply) {
        using var transaction = new SubTransaction(document);
        transaction.Start();
        try {
            if(apply() && transaction.Commit() == TransactionStatus.Committed) {
                return true;
            }
        } catch(Exception ex) when(ex is Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException) {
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

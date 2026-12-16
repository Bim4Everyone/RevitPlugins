using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitDocumenter.Models.RoomDimensions.Planning;

/// <summary>
/// Исключает общий размер после успешного создания цепочки на тот же пролёт.
/// </summary>
internal static class OverallDimensionFilter {
    public static void Apply(
        RoomRunResult room, int maxSegments, Action<VirtualDimension> create, bool openingTotalsOnly = false) {
        var options = room.PlanningOptions;
        var chains = room.Dimensions.Where(d => (d.Kind == "Openings" || (!openingTotalsOnly && d.Kind == "Chain"))
            && d.Anchors.Count > 2 && d.Anchors.Count - 1 <= maxSegments).ToList();
        var openingTotals = new HashSet<VirtualDimension>(chains.Select(d => d.OpeningWallTotal));
        var totals = room.Dimensions.Where(d => d.Anchors.Count == 2 && !d.WallThicknessSegment.HasValue
            && (openingTotals.Contains(d)
                || (!openingTotalsOnly && (d.Kind == "Overall" || (d.Kind == "Contour" && !d.InvolvesInner)))))
            .ToList();
        foreach(var total in totals) {
            foreach(var chain in chains.Where(d => CanReplace(d, total, options))) {
                // Сначала проверяем фактически построенную цепочку. При отказе общий размер остаётся в плане.
                if(chain.Status is null) {
                    if(chain.OpeningWallTotal == total) {
                        TextConflictCounter.ShortenOpeningLeaders(room, chain, total);
                    }
                    create(chain);
                }
                if(chain.Status == "Ok") {
                    room.Dimensions.Remove(total);
                    room.PlanningLog.Add($"Пропущен общий размер [{string.Join(", ", total.Sources)}]: "
                                         + $"цепочка [{string.Join(", ", chain.Sources)}] покрывает пролёт "
                                         + $"({chain.Anchors.Count - 1} сегм., порог {maxSegments})");
                    break;
                }
            }
        }
    }

    internal static bool CanReplace(VirtualDimension chain, VirtualDimension total, PlanningOptions options) {
        if(chain.OpeningWallTotal == total) {
            return true;
        }
        if(!CoversSpan(chain, total, options.CoordinateTolerance)) {
            return false;
        }
        return total.Kind == "Overall"
               || (total.Kind == "Contour" && !total.InvolvesInner && chain.Kind == "Chain" && !chain.InvolvesInner
                   && ContourDimensionPlanner.IsNearForDuplicate(chain, total, options));
    }

    private static bool CoversSpan(VirtualDimension chain, VirtualDimension total, double tolerance) {
        return chain.Direction.DistanceTo(total.Direction) <= 1e-6
               && Math.Abs(chain.Min - total.Min) <= tolerance
               && Math.Abs(chain.Max - total.Max) <= tolerance;
    }
}

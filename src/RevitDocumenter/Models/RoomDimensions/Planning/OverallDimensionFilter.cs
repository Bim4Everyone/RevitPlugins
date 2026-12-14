using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitDocumenter.Models.RoomDimensions.Planning;

/// <summary>
/// Исключает общий размер после успешного создания цепочки на тот же пролёт.
/// </summary>
internal static class OverallDimensionFilter {
    public static void Apply(RoomRunResult room, int maxSegments, Action<VirtualDimension> create) {
        double tolerance = room.PlanningOptions.CoordinateTolerance;
        var chains = room.Dimensions.Where(d => (d.Kind is "Chain" or "Openings")
            && d.Anchors.Count > 2 && d.Anchors.Count - 1 <= maxSegments).ToList();
        var openingTotals = new HashSet<VirtualDimension>(chains.Select(d => d.OpeningWallTotal));
        var totals = room.Dimensions.Where(d => d.Anchors.Count == 2 && !d.WallThicknessSegment.HasValue
            && (d.Kind == "Overall" || openingTotals.Contains(d))).ToList();
        foreach(var total in totals) {
            foreach(var chain in chains) {
                if(chain.OpeningWallTotal != total && (total.Kind != "Overall" || !CoversSpan(chain, total, tolerance))) {
                    continue;
                }

                // Сначала проверяем фактически построенную цепочку. При отказе общий размер остаётся в плане.
                if(chain.Status is null) {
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

    private static bool CoversSpan(VirtualDimension chain, VirtualDimension total, double tolerance) {
        return chain.Direction.DistanceTo(total.Direction) <= 1e-6
               && Math.Abs(chain.Min - total.Min) <= tolerance
               && Math.Abs(chain.Max - total.Max) <= tolerance;
    }
}

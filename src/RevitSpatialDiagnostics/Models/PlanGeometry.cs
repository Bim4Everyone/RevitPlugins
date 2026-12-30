using System.Collections.Generic;
using System.Windows;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Геометрия выбранного объекта для нескольких кадров и масштабов.</summary>
internal sealed class PlanGeometry {
    /// <summary>Сохраняет независимые ветви и номера, не соединяя линии через разрывы.</summary>
    public PlanGeometry(SpatialItem? item, ContourIssue? selected, PlanCrop crop) {
        Paths = (item?.Boundary ?? [])
            .SelectMany(part => crop.Clip(part.Draw()))
            .ToArray();
        Markers = (item?.Issues ?? [])
            .Where(issue => issue.Finding != null)
            .Where(issue => crop.ContainsPath(issue.Finding!.Target.Draw()))
            .OrderBy(issue => issue == selected)
            .Select(issue => new PlanMarker(issue.Finding!, issue.Number, issue == selected, crop))
            .ToArray();

        Bounds = GetBounds(Paths);
    }

    public IReadOnlyList<IReadOnlyList<Point>> Paths { get; }
    public IReadOnlyList<PlanMarker> Markers { get; }
    public Rect Bounds { get; }

    // Размеры для отсечения и команды «Показать всё» не зависят от размеров экранных подписей.
    private static Rect GetBounds(IReadOnlyList<IReadOnlyList<Point>> paths) {
        var bounds = Rect.Empty;
        foreach(var path in paths) {
            foreach(var point in path) {
                bounds.Union(point);
            }
        }

        return bounds;
    }
}

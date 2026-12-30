using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Обрезка в координатах модели. Пустой набор означает план без обрезки.</summary>
internal sealed class PlanCrop(IReadOnlyList<IReadOnlyList<Point>> regions) {
    private const double Tolerance = 1e-8;
    private readonly IReadOnlyList<IReadOnlyList<Point>> _regions = regions;

    public static PlanCrop Unlimited { get; } = new([]);

    /// <summary>Возвращает неопределённость при частичном пересечении с невидимой точкой размещения.</summary>
    public bool? IncludesRoom(Point? location, SpatialItem item) {
        if(location == null) {
            return null;
        }

        if(Contains(location.Value)) {
            return true;
        }

        if(item.HasNotice || item.Boundary.Count == 0) {
            return null;
        }

        // Если обрезка целиком внутри помещения, граница помещения с ней не пересекается.
        var paths = item.Boundary
            .Select(part => part.Draw())
            .ToArray();
        if(paths.Any(path => Clip(path).Any()) || _regions.Any(region => WithinRoom(region[0], paths))) {
            return null;
        }

        return false;
    }

    /// <summary>Проверяет концы и все участки между пересечениями с рёбрами невыпуклой обрезки.</summary>
    public bool ContainsPath(IReadOnlyList<Point> path) {
        if(path.Count == 0 || !Contains(path[0])) {
            return false;
        }

        if(_regions.Count == 0) {
            return true;
        }

        for(int i = 1; i < path.Count; i++) {
            if(!Contains(path[i]) || Intervals(path[i - 1], path[i]).Any(segment => !segment.Inside)) {
                return false;
            }
        }

        return true;
    }

    /// <summary>Ограничивает одинаково нативную графику и неподвижный слой над планом.</summary>
    public IEnumerable<IReadOnlyList<Point>> Clip(IReadOnlyList<Point> path) {
        if(ContainsPath(path)) {
            yield return path;
            yield break;
        }

        for(int i = 1; i < path.Count; i++) {
            foreach(var segment in Intervals(path[i - 1], path[i])) {
                if(segment.Inside) {
                    yield return new[] { segment.Start, segment.End };
                }
            }
        }
    }

    // Достаточно попадания в одну из областей разделённого плана.
    private bool Contains(Point point) {
        return _regions.Count == 0 || _regions.Any(polygon => Inside(polygon, point));
    }

    // Точка на стороне, в том числе в углу обрезки, принадлежит плану.
    private static bool Inside(IReadOnlyList<Point> polygon, Point point) {
        bool inside = false;
        for(int i = 0; i < polygon.Count; i++) {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            var delta = b - a;
            double distance = Math.Abs(Vector.CrossProduct(point - a, delta));
            if(distance <= Tolerance * delta.Length && (point - a) * (point - b) <= Tolerance * Tolerance) {
                return true;
            }

            inside ^= Crosses(a, b, point);
        }

        return inside;
    }

    // Чётность учитывает внутренние петли и не требует от помещения единственной внешней границы.
    private static bool WithinRoom(Point point, IEnumerable<IReadOnlyList<Point>> paths) {
        bool inside = false;
        foreach(var path in paths) {
            for(int i = 1; i < path.Count; i++) {
                inside ^= Crosses(path[i - 1], path[i], point);
            }
        }

        return inside;
    }

    // Горизонтальный луч учитывает общую вершину двух смежных сторон только один раз.
    private static bool Crosses(Point a, Point b, Point point) {
        return (a.Y > point.Y) != (b.Y > point.Y)
            && point.X < a.X + (point.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
    }

    // Между соседними пересечениями положение относительно всех полигонов постоянно.
    private IEnumerable<(Point Start, Point End, bool Inside)> Intervals(Point start, Point end) {
        var direction = end - start;
        if(direction.Length <= Tolerance) {
            yield return (start, end, Contains(start));
            yield break;
        }

        var cuts = new List<double> { 0, 1 };
        foreach(var polygon in _regions) {
            for(int i = 0; i < polygon.Count; i++) {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                double? offset = Intersection(start, direction, a, b);
                if(offset.HasValue) {
                    cuts.Add(offset.Value);
                }
            }
        }

        cuts.Sort();
        for(int i = 1; i < cuts.Count; i++) {
            if(cuts[i] > cuts[i - 1]) {
                var from = start + direction * cuts[i - 1];
                var to = start + direction * cuts[i];
                yield return (from, to, Contains(from + (to - from) / 2));
            }
        }
    }

    // На коллинеарной стороне достаточно пересечений с двумя соседними сторонами.
    private static double? Intersection(Point start, Vector direction, Point a, Point b) {
        var edge = b - a;
        double denominator = Vector.CrossProduct(direction, edge);
        if(denominator == 0) {
            return null;
        }

        double fraction = Vector.CrossProduct(a - start, edge) / denominator;
        double along = Vector.CrossProduct(a - start, direction) / denominator;
        return fraction is > 0 and < 1 && along is >= 0 and <= 1 ? fraction : null;
    }
}

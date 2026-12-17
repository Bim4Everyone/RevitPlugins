using System;
using System.Collections.Generic;
using System.Windows;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Ориентированный сегмент петли в координатах модели (футы).</summary>
internal sealed class BoundaryPart(Point start, Point end, Point? center = null, double sweep = 0) {
    public Point Start { get; } = start;
    public Point End { get; } = end;
    public Point? Center { get; } = center;
    public double Sweep { get; } = sweep;
    public string SourceId { get; set; } = string.Empty;
    public int Loop { get; set; }
    public int Index { get; set; }

    // Для неподдерживаемой кривой используем только исходные концы и эскиз для показа.
    public IReadOnlyList<Point>? Sketch { get; set; }

    public double Radius => Center.HasValue ? (Start - Center.Value).Length : 0;
    public double Length => Center.HasValue ? Math.Abs(Sweep) * Radius : (End - Start).Length;
    public double StartAngle => Math.Atan2(Start.Y - Center!.Value.Y, Start.X - Center.Value.X);
    public bool CanIntersect => Sketch == null && Length > 0;

    /// <summary>Возвращает точку с относительным параметром на отрезке или дуге.</summary>
    public Point At(double fraction) {
        if(Center is not Point origin) {
            return Start + (End - Start) * fraction;
        }

        double angle = StartAngle + Sweep * fraction;
        return origin + Radius * new Vector(Math.Cos(angle), Math.Sin(angle));
    }

    /// <summary>Аппроксимирует только для вывода графики. Точные концы берутся из исходных данных.</summary>
    public IReadOnlyList<Point> Draw() {
        if(Sketch != null) {
            return Sketch;
        }

        double angle = Math.Abs(Sweep);
        int count = Math.Max(1, (int) Math.Ceiling(64 * angle));
        var points = new Point[count + 1];
        points[0] = Start;
        for(int i = 1; i < count; i++) {
            points[i] = At((double) i / count);
        }

        points[count] = End;
        return points;
    }

    /// <summary>Для предварительного отбора пар дугу ограничивает вся окружность.</summary>
    public Rect GetBounds() {
        if(Center is not Point origin) {
            return new Rect(Start, End);
        }

        double radius = Radius;
        return new Rect(origin.X - radius, origin.Y - radius, 2 * radius, 2 * radius);
    }

    /// <summary>Исключает концы кривой, в том числе общую вершину соседей.</summary>
    public bool ContainsInterior(Point point, double tolerance) {
        if(Center is not Point origin) {
            double length = Length;
            double distance = (point - Start) * (End - Start) / length;
            return distance > tolerance && distance < length - tolerance;
        }

        double angle = Math.Atan2(point.Y - origin.Y, point.X - origin.X);
        double turn = Math.Sign(Sweep) * (angle - StartAngle);
        double offset = turn < 0 ? turn + 2 * Math.PI : turn;
        return offset * Radius > tolerance && (Math.Abs(Sweep) - offset) * Radius > tolerance;
    }
}

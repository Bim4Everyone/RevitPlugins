using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services;

/// <summary>Проверяет направленные петли без сшивания, перестановки и округления точек Revit.</summary>
internal sealed class ContourAnalysis {
    private const double FullTurn = 2 * Math.PI;
    private readonly List<ContourFinding> _findings = [];

    public IReadOnlyList<ContourFinding> Findings => _findings;

    /// <summary>Проверяет стыки, затем каждую неупорядоченную пару в пределах одной петли.</summary>
    public void AddLoop(IReadOnlyList<BoundaryPart?> loop) {
        for(int i = 0; i < loop.Count; i++) {
            var next = loop[(i + 1) % loop.Count];
            if(loop[i] is BoundaryPart current && next != null) {
                CheckGap(current, next);
            }
        }

        var parts = loop
            .OfType<BoundaryPart>()
            .Where(part => part.CanIntersect)
            .Select(part => (Part: part, Bounds: part.GetBounds()))
            .OrderBy(item => item.Bounds.Left)
            .ToArray();
        for(int i = 0; i < parts.Length; i++) {
            var first = parts[i];
            for(int j = i + 1; j < parts.Length && parts[j].Bounds.Left <= first.Bounds.Right; j++) {
                if(first.Bounds.IntersectsWith(parts[j].Bounds)) {
                    CheckPair(first.Part, parts[j].Part);
                }
            }
        }
    }

    // Допуск на представление координат double, без пользовательского порога ширины щели.
    private static double Precision(Point a, Point b) {
        double x = Math.Max(Math.Abs(a.X), Math.Abs(b.X));
        double y = Math.Max(Math.Abs(a.Y), Math.Abs(b.Y));
        return Math.Max(1e-12, 2e-15 * Math.Max(x, y));
    }

    // Сравнивает выход и вход соседей, включая замыкающий стык.
    private void CheckGap(BoundaryPart a, BoundaryPart b) {
        if((a.End - b.Start).Length > Precision(a.End, b.Start)) {
            var gap = new BoundaryPart(a.End, b.Start);
            _findings.Add(new ContourFinding(ContourIssueKind.Gap, a, b, gap));
        }
    }

    // Выбирает аналитический расчёт для пары, не используя ломаную отрисовки.
    private void CheckPair(BoundaryPart a, BoundaryPart b) {
        double tolerance = Math.Max(Precision(a.Start, a.End), Precision(b.Start, b.End));
        if(a.Center == null && b.Center == null) {
            CheckLines(a, b, tolerance);
        } else if(a.Center != null && b.Center != null) {
            CheckCircles(a, b, tolerance);
        } else if(a.Center != null) {
            CheckLineCircle(b, a, tolerance);
        } else {
            CheckLineCircle(a, b, tolerance);
        }
    }

    // На одной прямой пересекает интервалы независимо от направления обхода.
    private void CheckLines(BoundaryPart a, BoundaryPart b, double tolerance) {
        var direction = (a.End - a.Start) / a.Length;
        var other = b.End - b.Start;
        var offset = b.Start - a.Start;
        double determinant = Vector.CrossProduct(direction, other);
        if(Math.Abs(determinant) > tolerance && Math.Abs(determinant) * a.Length > tolerance * b.Length) {
            double distance = Vector.CrossProduct(offset, other) / determinant;
            AddCrossing(a, b, a.Start + distance * direction, tolerance);
            return;
        }

        if(Math.Abs(Vector.CrossProduct(direction, offset)) > tolerance
           || Math.Abs(Vector.CrossProduct(direction, b.End - a.Start)) > tolerance) {
            return;
        }

        double start = offset * direction;
        double end = (b.End - a.Start) * direction;
        double low = Math.Max(0, Math.Min(start, end));
        double high = Math.Min(a.Length, Math.Max(start, end));
        if(high - low > tolerance) {
            var common = new BoundaryPart(a.Start + low * direction, a.Start + high * direction);
            _findings.Add(new ContourFinding(ContourIssueKind.Overlap, a, b, common));
        }
    }

    // Строит хорду через проекцию центра. Касание не является поперечным пересечением.
    private void CheckLineCircle(BoundaryPart line, BoundaryPart arc, double tolerance) {
        var direction = (line.End - line.Start) / line.Length;
        var center = arc.Center!.Value;
        var foot = line.Start + ((center - line.Start) * direction) * direction;
        double distance = (foot - center).Length;
        if(arc.Radius - distance <= tolerance) {
            return;
        }

        var half = Math.Sqrt((arc.Radius - distance) * (arc.Radius + distance)) * direction;
        AddCrossing(line, arc, foot - half, tolerance);
        AddCrossing(line, arc, foot + half, tolerance);
    }

    // Различает общую окружность и две точки пересечения разных окружностей.
    private void CheckCircles(BoundaryPart a, BoundaryPart b, double tolerance) {
        var axis = b.Center!.Value - a.Center!.Value;
        double distance = axis.Length;
        double difference = a.Radius - b.Radius;
        double sum = a.Radius + b.Radius;
        if(distance <= tolerance && Math.Abs(difference) <= tolerance) {
            CheckArcIntervals(a, b, tolerance);
            return;
        }

        if(distance >= sum - tolerance || distance <= Math.Abs(difference) + tolerance) {
            return;
        }

        axis /= distance;
        double offset = (distance + difference * sum / distance) / 2;
        var foot = a.Center.Value + offset * axis;
        double half = Math.Sqrt(Math.Max(0, (a.Radius - offset) * (a.Radius + offset)));
        var normal = new Vector(-axis.Y, axis.X) * half;
        AddCrossing(a, b, foot - normal, tolerance);
        AddCrossing(a, b, foot + normal, tolerance);
    }

    // Разворачивает интервалы относительно начала первой дуги, включая переход через нулевой угол.
    private void CheckArcIntervals(BoundaryPart a, BoundaryPart b, double tolerance) {
        double start = a.StartAngle + Math.Min(0, a.Sweep);
        double delta = b.StartAngle + Math.Min(0, b.Sweep) - start;
        delta -= Math.Floor(delta / FullTurn) * FullTurn;
        for(int shift = -1; shift <= 0; shift++) {
            double left = delta + shift * FullTurn;
            double low = Math.Max(0, left);
            double high = Math.Min(Math.Abs(a.Sweep), left + Math.Abs(b.Sweep));
            if((high - low) * a.Radius <= tolerance) {
                continue;
            }

            var from = a.At((start + low - a.StartAngle) / a.Sweep);
            var to = a.At((start + high - a.StartAngle) / a.Sweep);
            var common = new BoundaryPart(from, to, a.Center, high - low);
            _findings.Add(new ContourFinding(ContourIssueKind.Overlap, a, b, common));
        }
    }

    // Отсекает продолжения кривых, касания вершин и общие концы.
    private void AddCrossing(BoundaryPart a, BoundaryPart b, Point point, double tolerance) {
        if(a.ContainsInterior(point, tolerance) && b.ContainsInterior(point, tolerance)) {
            var target = new BoundaryPart(point, point);
            _findings.Add(new ContourFinding(ContourIssueKind.Crossing, a, b, target));
        }
    }
}

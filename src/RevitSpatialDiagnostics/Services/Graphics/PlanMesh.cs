using System;
using System.Collections.Generic;
using System.Windows;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services.Graphics;

/// <summary>Преобразует контур и выделенные участки в плоские цветные треугольники для ортогонального плана.</summary>
internal sealed class PlanMesh {
    private const int CircleSteps = 32;
    private static readonly Vector[] _circle = CreateCircle();
    private readonly List<PlanTriangle> _triangles = [];
    private readonly double _pixel;

    /// <summary>Размеры условных знаков заданы в пикселях текущей камеры.</summary>
    public PlanMesh(PlanGeometry geometry, double pixel) {
        _pixel = pixel;
        Build(geometry);
    }

    public IReadOnlyList<PlanTriangle> Triangles => _triangles;

    // Передаёт контур и участки стыков. Условный знак рисуется целиком поверх них.
    private void Build(PlanGeometry geometry) {
        foreach(var path in geometry.Paths) {
            Stroke(path, 2.5, PlanInk.Boundary);
        }

        foreach(var marker in geometry.Markers) {
            switch(marker.Kind) {
                case ContourIssueKind.Overlap:
                    Stroke(marker.Target, 4, PlanInk.Highlight);
                    break;
                case ContourIssueKind.Gap:
                    DrawGap(marker.Target[0], marker.Target[1]);
                    break;
                case ContourIssueKind.Crossing:
                    DrawCrossing(marker);
                    break;
            }
        }
    }

    // Подсветка пересечения учитывает ту же обрезку, что и основные ветви контура.
    private void DrawCrossing(PlanMarker marker) {
        foreach(var branch in marker.Branches) {
            DrawBranch(branch, marker.Center);
        }
    }

    // Если концы сливаются, точку показывает одно кольцо. Выноски не смещают её в сторону.
    private void DrawGap(Point start, Point end) {
        if((end - start).Length < 9 * _pixel) {
            return;
        }

        Line(start, end, 2, PlanInk.Joint);
        Circle(start, 4, 0, PlanInk.Joint);
        Circle(end, 4, 0, PlanInk.Joint);
        Circle(start, 2.5, 0, PlanInk.Start);
        Circle(end, 2.5, 0, PlanInk.End);
    }

    // Обрезает подсвеченные ветви окружностью вокруг точки пересечения.
    private void DrawBranch(IReadOnlyList<Point> path, Point center) {
        double radius = 28 * _pixel;
        for(int i = 1; i < path.Count; i++) {
            var vector = path[i] - path[i - 1];
            double length = vector.Length;
            if(length <= 0) {
                continue;
            }

            var axis = vector / length;
            var delta = center - path[i - 1];
            double distance = Math.Abs(Vector.CrossProduct(axis, delta));
            if(distance >= radius) {
                continue;
            }

            double half = Math.Sqrt(radius * radius - distance * distance);
            double from = Math.Max(0, delta * axis - half);
            double to = Math.Min(length, delta * axis + half);
            if(to > from) {
                Line(path[i - 1] + axis * from, path[i - 1] + axis * to, 3.5, PlanInk.Highlight);
            }
        }
    }

    // Обводит ломаную каждого исходного сегмента отдельно.
    private void Stroke(IReadOnlyList<Point> points, double width, PlanInk ink) {
        for(int i = 1; i < points.Count; i++) {
            Line(points[i - 1], points[i], width, ink);
        }
    }

    // Ширина линии в DirectContext3D задаётся геометрией узкой полосы.
    private void Line(Point from, Point to, double width, PlanInk ink) {
        var delta = to - from;
        double length = delta.Length;
        if(length <= 0) {
            return;
        }

        var normal = new Vector(-delta.Y, delta.X) * (width * _pixel / (2 * length));

        _triangles.Add(new PlanTriangle(from - normal, to - normal, to + normal, ink));
        _triangles.Add(new PlanTriangle(from - normal, to + normal, from + normal, ink));
    }

    // Нулевая ширина обводки означает залитый круг.
    private void Circle(Point center, double radius, double width, PlanInk ink) {
        double outer = (radius + width / 2) * _pixel;
        double inner = width == 0 ? 0 : (radius - width / 2) * _pixel;
        for(int i = 0; i < CircleSteps; i++) {
            var a = center + outer * _circle[i];
            var b = center + outer * _circle[i + 1];
            var c = center + inner * _circle[i];
            _triangles.Add(new PlanTriangle(a, b, c, ink));
            if(inner > 0) {
                var d = center + inner * _circle[i + 1];
                _triangles.Add(new PlanTriangle(b, d, c, ink));
            }
        }
    }

    // Повторно использует направления радиусов для всех окружностей.
    private static Vector[] CreateCircle() {
        var points = new Vector[CircleSteps + 1];
        for(int i = 0; i < CircleSteps; i++) {
            double angle = 2 * Math.PI * i / CircleSteps;
            points[i] = new Vector(Math.Cos(angle), Math.Sin(angle));
        }

        points[CircleSteps] = points[0];
        return points;
    }
}

using System.Windows;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Один плоский треугольник в координатах модели. Порядок вершин обращён к наблюдателю.</summary>
internal readonly struct PlanTriangle(Point a, Point b, Point c, PlanInk ink) {
    public Point A { get; } = a;
    public Point B { get; } = b;
    public Point C { get; } = c;
    public PlanInk Ink { get; } = ink;
}

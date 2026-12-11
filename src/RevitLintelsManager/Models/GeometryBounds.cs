using System;

using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Мировые границы для предварительного отбора и выбора конечного предела поиска.</summary>
internal sealed class GeometryBounds(GeometryPoint min, GeometryPoint max) {
    public GeometryPoint Min { get; } = min;
    public GeometryPoint Max { get; } = max;

    /// <summary>Проверяет наложение проекции отрезка на три координатные оси рамки.</summary>
    public bool Overlaps(GeometryPoint a, GeometryPoint b, double epsilon) {
        return Min.X <= Math.Max(a.X, b.X) + epsilon
               && Max.X >= Math.Min(a.X, b.X) - epsilon
               && Min.Y <= Math.Max(a.Y, b.Y) + epsilon
               && Max.Y >= Math.Min(a.Y, b.Y) - epsilon
               && Min.Z <= Math.Max(a.Z, b.Z) + epsilon
               && Max.Z >= Math.Min(a.Z, b.Z) - epsilon;
    }
}

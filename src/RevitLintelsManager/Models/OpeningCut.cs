using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Границы прямоугольного выреза в футах и плоскости установки перемычки.</summary>
internal sealed class OpeningCut(
    AlignmentPlanes targetPlanes,
    double width,
    double height,
    bool headFromAdjacentElement = false) {
    public AlignmentPlanes TargetPlanes { get; } = targetPlanes;
    public GeometryPoint TopCenter => TargetPlanes.Center;
    public double Width { get; } = width;
    public double Height { get; } = height;
    public bool HeadFromAdjacentElement { get; } = headFromAdjacentElement;
}

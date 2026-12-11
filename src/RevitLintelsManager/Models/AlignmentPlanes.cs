using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Три плоскости установки заданы общей точкой и единичными нормалями в координатах модели.</summary>
internal sealed class AlignmentPlanes(
    GeometryPoint center,
    GeometryPoint centerNormal,
    GeometryPoint longitudinalNormal,
    GeometryPoint heightNormal) {
    public GeometryPoint Center { get; } = center;
    public GeometryPoint CenterNormal { get; } = centerNormal;
    public GeometryPoint LongitudinalNormal { get; } = longitudinalNormal;
    public GeometryPoint HeightNormal { get; } = heightNormal;
}

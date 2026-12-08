using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Три плоскости установки заданы общей точкой и единичными нормалями в координатах модели.</summary>
internal sealed class AlignmentPlanes(GeometryPoint center, GeometryPoint centerNormal,
    GeometryPoint longitudinalNormal, GeometryPoint heightNormal) {
    public GeometryPoint Center { get; } = center;

    /// <summary>Нормаль поперечной плоскости через середину ширины, положительное направление оси X.</summary>
    public GeometryPoint CenterNormal { get; } = centerNormal;

    /// <summary>Нормаль продольной плоскости через середину толщины стены.</summary>
    public GeometryPoint LongitudinalNormal { get; } = longitudinalNormal;

    /// <summary>Нормаль нижней опорной плоскости семейства, устанавливаемой на верх выреза.</summary>
    public GeometryPoint HeightNormal { get; } = heightNormal;
}

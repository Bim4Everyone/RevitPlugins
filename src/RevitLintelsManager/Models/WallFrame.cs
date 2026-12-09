using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Правая система прямой вертикальной стены с началом посередине между боковыми плоскостями.</summary>
internal sealed class WallFrame(GeometryPoint origin, double xCos, double xSin, double thickness) {
    public GeometryPoint Origin { get; } = origin;
    public double Thickness { get; } = thickness;
    public GeometryPoint Along { get; } = new(xCos, xSin, 0);
    public GeometryPoint Normal { get; } = new(-xSin, xCos, 0);

    /// <summary>Проецирует смещение от начала на продольную ось стены, её нормаль и вертикаль.</summary>
    public GeometryPoint ToLocal(GeometryPoint point) {
        double dx = point.X - Origin.X;
        double dy = point.Y - Origin.Y;
        return new GeometryPoint(dx * Along.X + dy * Along.Y, dx * Normal.X + dy * Normal.Y, point.Z - Origin.Z);
    }

    /// <summary>Возвращает точку модели по координатам в системе стены.</summary>
    public GeometryPoint ToWorld(double x, double y, double z) {
        return new GeometryPoint(
            Origin.X + Along.X * x + Normal.X * y,
            Origin.Y + Along.Y * x + Normal.Y * y,
            Origin.Z + z);
    }
}

namespace RevitLintelsManager.Struct;

/// <summary>Координаты в футах Revit. Оси хранятся единичными векторами.</summary>
internal readonly struct GeometryPoint(double x, double y, double z) {

    public double X { get; } = x;
    public double Y { get; } = y;
    public double Z { get; } = z;
}

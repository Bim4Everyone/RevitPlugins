using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

internal sealed class Reveal(RevealSide side, double xmin, double xmax, double zmin, double zmax) {
    public RevealSide Side { get; } = side;
    public double XMin { get; } = xmin;
    public double XMax { get; } = xmax;
    public double ZMin { get; } = zmin;
    public double ZMax { get; } = zmax;
}

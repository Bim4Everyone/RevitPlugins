using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Struct;

using static RevitLintelsManager.Services.Geometry.RevitGeometry;

namespace RevitLintelsManager.Services.Geometry;

internal sealed class EndProbe(
    OpeningLintelMatch match,
    RetainedLintelEnds end,
    GeometryPoint start,
    GeometryPoint direction,
    double bearingFeet) {
    public OpeningLintelMatch Match { get; } = match;
    public RetainedLintelEnds End { get; } = end;
    public GeometryPoint Start { get; } = start;
    public GeometryPoint Direction { get; } = direction;
    public double BearingFeet { get; } = bearingFeet;
    public GeometryPoint Point { get; } = AsPoint(AsXyz(start) + AsXyz(direction) * bearingFeet);
    public bool InOrdinaryWall { get; set; }
    public bool InConcreteWall { get; set; }
}

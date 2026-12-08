using System.Collections.Generic;

using RevitLintelsManager.Models;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Services.Geometry;

internal sealed class OpeningProbeColumn(ManagerOpeningSnapshot opening, GeometryPoint origin) {

    public ManagerOpeningSnapshot Opening { get; } = opening;
    public GeometryPoint Origin { get; } = origin;
    public List<(UpperStructureSource Candidate, GeometryBounds Bounds)> Candidates { get; } = [];
}

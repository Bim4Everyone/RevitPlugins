using System.Collections.Generic;

namespace RevitLintelsManager.Models;

/// <summary>Расстояния до сечений конструкции в пределах толщины перемычки, в футах от кромки проёма.</summary>
internal sealed class BearingIntersection(
    bool concrete,
    bool steel,
    IReadOnlyList<double> distances) {
    public bool Concrete { get; } = concrete;
    public bool Steel { get; } = steel;
    public IReadOnlyList<double> Distances { get; } = distances;
}

using System.Collections.Generic;
using System.Linq;

namespace RevitLintelsManager.Models.Configs;

/// <summary>Зафиксированная группа правил с назначенными типами стен.</summary>
internal sealed class PlacementRuleSnapshot(
    IEnumerable<ConfigElementKey> wallTypes,
    IEnumerable<LintelRuleSnapshot> rules) {
    public IReadOnlyList<ConfigElementKey> WallTypes { get; } = wallTypes
        .ToList()
        .AsReadOnly();

    public IReadOnlyList<LintelRuleSnapshot> Rules { get; } = rules
        .ToList()
        .AsReadOnly();
}

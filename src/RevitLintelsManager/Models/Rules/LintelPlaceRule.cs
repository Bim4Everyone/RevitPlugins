using System.Collections.Generic;

using pyRevitLabs.Json;

namespace RevitLintelsManager.Models.Rules;

internal class LintelPlaceRule(string lintelPlaceRuleName, IEnumerable<LintelRule> lintelRules,
    IEnumerable<string> wallTypeNames) {
    [JsonConstructor]
    public LintelPlaceRule(string lintelPlaceRuleName, IEnumerable<LintelRule> lintelRules)
        : this(lintelPlaceRuleName, lintelRules, wallTypeNames: []) {
    }

    public string LintelPlaceRuleName { get; } = lintelPlaceRuleName;
    public IEnumerable<LintelRule> LintelRules { get; } = lintelRules;

    [JsonIgnore]
    public IEnumerable<string> WallTypeNames { get; } = wallTypeNames;
}

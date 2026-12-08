using System.Collections.Generic;

using pyRevitLabs.Json;

namespace RevitLintelsManager.Models.Settings;

internal class LintelWallSettings(string ruleConfigName, string lintelPlaceRuleName, IEnumerable<string> wallTypeNames) {
    [JsonConstructor]
    public LintelWallSettings(string ruleConfigName, string lintelPlaceRuleName)
        : this(ruleConfigName, lintelPlaceRuleName, wallTypeNames: []) {
    }

    public string RuleConfigName { get; } = ruleConfigName;
    public string LintelPlaceRuleName { get; } = lintelPlaceRuleName;

    [JsonProperty]
    public IEnumerable<string> WallTypeNames { get; private set; } = wallTypeNames;
}

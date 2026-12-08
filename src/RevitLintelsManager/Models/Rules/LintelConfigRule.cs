using System.Collections.Generic;

using pyRevitLabs.Json;

namespace RevitLintelsManager.Models.Rules;

[method: JsonConstructor]
internal class LintelConfigRule(string ruleConfigName, IEnumerable<LintelPlaceRule> lintelPlaceRules) {

    public string RuleConfigName { get; set; } = ruleConfigName;
    public IEnumerable<LintelPlaceRule> LintelPlaceRules { get; } = lintelPlaceRules;
}

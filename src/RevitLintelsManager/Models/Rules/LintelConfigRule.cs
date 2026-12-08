using System.Collections.Generic;

namespace RevitLintelsManager.Models;

internal class LintelConfigRule {
    public string RuleConfigName { get; set; }
    public IEnumerable<LintelPlaceRule> LintelPlaceRules { get; set; }
}

using System.Collections.Generic;
using System.Linq;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

internal class ClashFilter {
    private readonly (ClashFilterRule Rule, ClashPropertyViewModel Property)[] _activeRules;

    public ClashFilter(
        bool matchAll,
        IReadOnlyList<ClashFilterRule> rules,
        IReadOnlyDictionary<string, ClashPropertyViewModel> properties) {
        MatchAll = matchAll;
        Rules = rules;
        _activeRules = rules.Where(rule => rule.IsActive && properties.ContainsKey(rule.PropertyKey))
            .Select(rule => (rule, properties[rule.PropertyKey]))
            .ToArray();
    }

    public bool MatchAll { get; }
    public IReadOnlyList<ClashFilterRule> Rules { get; }
    public int ActiveRuleCount => _activeRules.Length;

    public bool UsesProperty(string propertyKey) {
        return _activeRules.Any(entry => entry.Property.Key == propertyKey);
    }

    public bool IsMatch(IClashViewModel clash) {
        foreach(var (rule, property) in _activeRules) {
            if(rule.IsMatch(property.GetText(clash)) != MatchAll) {
                return !MatchAll;
            }
        }

        return MatchAll || _activeRules.Length == 0;
    }
}

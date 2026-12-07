using System;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

internal class ClashFilterRule(string propertyKey, ClashFilterOperator? filterOperator, string value) {
    public string PropertyKey { get; } = propertyKey;
    public ClashFilterOperator? Operator { get; } = filterOperator;
    public string Value { get; } = value;

    public bool IsActive => PropertyKey is not null && Operator is not null
        && (!string.IsNullOrWhiteSpace(Value)
            || Operator is ClashFilterOperator.Equals or ClashFilterOperator.NotEquals);

    public bool IsMatch(string text) {
        string value = Value ?? string.Empty;
        const StringComparison comparison = StringComparison.CurrentCultureIgnoreCase;
        return Operator switch {
            ClashFilterOperator.Contains => text.IndexOf(value, comparison) >= 0,
            ClashFilterOperator.NotContains => text.IndexOf(value, comparison) < 0,
            ClashFilterOperator.Equals => text.Equals(value, comparison),
            ClashFilterOperator.NotEquals => !text.Equals(value, comparison),
            ClashFilterOperator.StartsWith => text.StartsWith(value, comparison),
            _ => throw new InvalidOperationException()
        };
    }
}

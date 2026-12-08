using RevitLintelsManager.Models;

namespace RevitLintelsManager.Views;

internal readonly struct ScrollAnchor(ManagerGroupKey groupKey, ManagerItemKey? itemKey, double offset) {
    public ManagerGroupKey GroupKey { get; } = groupKey;
    public ManagerItemKey? ItemKey { get; } = itemKey;
    public double Offset { get; } = offset;
}

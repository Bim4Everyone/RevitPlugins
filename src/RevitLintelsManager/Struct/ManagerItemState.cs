using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;

namespace RevitLintelsManager.ViewModels;

/// <summary>Состояние строки вне диапазона без снимка элемента и объектов представления.</summary>
internal readonly struct ManagerItemState(ManagerGroupKey groupKey, bool isChecked,
    ManagerAction? manualAction, long? openingId, long? lintelId) {
    public ManagerGroupKey GroupKey { get; } = groupKey;
    public bool IsChecked { get; } = isChecked;
    public ManagerAction? ManualAction { get; } = manualAction;
    public long? OpeningId { get; } = openingId;
    public long? LintelId { get; } = lintelId;
}

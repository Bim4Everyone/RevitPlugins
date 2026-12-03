namespace RevitLintelsManager.Models;

/// <summary>Проанализированная строка для существующих представлений менеджера.</summary>
internal sealed class ManagerAnalyzedRow(ManagerItemSnapshot snapshot, ManagerElementPresentation opening,
    ManagerElementPresentation lintel, OpeningLintelMatch match, LintelComparison comparison) {
    public ManagerItemSnapshot Snapshot { get; } = snapshot;
    public ManagerElementPresentation Opening { get; } = opening;
    public ManagerElementPresentation Lintel { get; } = lintel;
    internal OpeningLintelMatch _match { get; } = match;
    internal LintelComparison _comparison { get; } = comparison;
}

using System.Collections.Generic;

namespace RevitLintelsManager.Models;

/// <summary>Факты исходного документа; ключ документа и поколение хранятся в ответе на запрос.</summary>
internal sealed class ManagerProjectSnapshot(
    IReadOnlyList<OpeningLintelMatch> matches,
    int unreadableCount,
    IReadOnlyDictionary<string, LintelCalculation> calculations,
    ProcessingReadData processingData) {
    public IReadOnlyList<OpeningLintelMatch> Matches { get; } = matches;
    public int UnreadableCount { get; } = unreadableCount;
    public IReadOnlyDictionary<string, LintelCalculation> Calculations { get; } = calculations;
    public ProcessingReadData ProcessingData { get; } = processingData;
    public ISet<long> ScopeIds { get; set; }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Models;

/// <summary>Состояние запуска без объектов Revit API.</summary>
internal sealed class ManagerSessionState(
    ManagerConfigSnapshot config,
    string initialViewUniqueId,
    IEnumerable<string> initialSelectionUniqueIds,
    ManagerScope initialScope = ManagerScope.Project) {
    private long _generation;

    public Guid DocumentToken { get; } = Guid.NewGuid();
    public ManagerConfigSnapshot Config { get; } = config;
    public string InitialViewUniqueId { get; } = initialViewUniqueId;

    public IReadOnlyList<string> InitialSelectionUniqueIds { get; } = initialSelectionUniqueIds
        .ToList()
        .AsReadOnly();

    public ManagerScope InitialScope { get; } = initialScope;
    public bool IsBlocked { get; set; }
    public bool IsClosing { get; set; }
    public ManagerNavigationStamp NavigationStamp { get; set; }
    public ManagerDocumentContext AnalysisContext { get; set; }
    public long Generation => Interlocked.Read(ref _generation);

    /// <summary>Инвалидирует прежние запросы и возвращает следующее поколение данных.</summary>
    public long AdvanceGeneration() {
        return Interlocked.Increment(ref _generation);
    }
}

using System;
using System.Threading;

using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Models;

/// <summary>Состояние запуска без объектов Revit API.</summary>
internal sealed class ManagerSessionState(ManagerConfigSnapshot config) {
    private long _generation;

    public Guid DocumentToken { get; } = Guid.NewGuid();
    public ManagerConfigSnapshot Config { get; } = config;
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

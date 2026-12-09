using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Контракт независимой строки менеджера.</summary>
internal sealed class ManagerItemSnapshot(
    ManagerItemKey key,
    ManagerGroupKey groupKey,
    IEnumerable<ManagerDiagnostic> diagnostics,
    IEnumerable<ManagerAction> allowedActions,
    ManagerAction defaultAction,
    ManagerCorrection corrections = ManagerCorrection.None) {
    public ManagerItemKey Key { get; } = key;
    public ManagerGroupKey GroupKey { get; } = groupKey;

    public IReadOnlyList<ManagerDiagnostic> Diagnostics { get; } = diagnostics
        .ToList()
        .AsReadOnly();

    public IReadOnlyList<ManagerAction> AllowedActions { get; } = allowedActions
        .ToList()
        .AsReadOnly();

    public ManagerAction DefaultAction { get; } = defaultAction;
    public ManagerCorrection Corrections { get; } = corrections;
}

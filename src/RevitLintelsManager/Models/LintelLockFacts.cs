using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Результат одного чтения. Идентификаторы зависимостей относятся к исходному документу.</summary>
internal sealed class LintelLockFacts(
    LintelLockState state,
    LintelLockReason reason = LintelLockReason.None,
    IEnumerable<string> dependencyIds = null) {
    public LintelLockState State { get; } = state;
    public LintelLockReason Reason { get; } = reason;

    public IReadOnlyList<string> DependencyIds { get; } = dependencyIds is null
        ? Array.Empty<string>()
        : dependencyIds
            .Where(id => id is not null)
            .Distinct()
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList()
            .AsReadOnly();

    public bool? IsLocked =>
        State switch {
            LintelLockState.Confirmed => true,
            LintelLockState.Absent or LintelLockState.UnsuitableDependency => false,
            _ => null
        };
}

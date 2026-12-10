using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Неизменяемый запрос чтения диапазона или навигации в исходном документе.</summary>
internal sealed class ManagerRequest(
    Guid documentToken,
    long generation,
    ManagerScope scope = ManagerScope.Project,
    bool resolveInitialScope = false,
    IEnumerable<ManagerItemKey> deletionCandidates = null,
    IEnumerable<ManagerItemKey> navigationItems = null) {
    public Guid DocumentToken { get; } = documentToken;
    public long Generation { get; } = generation;
    public ManagerScope Scope { get; } = scope;
    public bool ResolveInitialScope { get; } = resolveInitialScope;

    public IReadOnlyList<ManagerItemKey> DeletionCandidates { get; } = deletionCandidates is null
        ? Array.Empty<ManagerItemKey>()
        : deletionCandidates
            .ToList()
            .AsReadOnly();

    public IReadOnlyList<ManagerItemKey> NavigationItems { get; } = navigationItems?
        .Distinct()
        .ToList()
        .AsReadOnly();
}

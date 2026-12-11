using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Результат чтения контекста; не содержит объектов Revit API.</summary>
internal sealed class ManagerDocumentContext {
    /// <summary>Связывает готовые строки и данные записи с поколением исходного документа.</summary>
    public ManagerDocumentContext(
        Guid documentToken,
        long generation,
        ManagerProjectSnapshot project,
        ManagerScopeStamp scopeStamp,
        IEnumerable<ManagerItemKey> removedKeys,
        IEnumerable<ManagerAnalyzedRow> rows) {
        DocumentToken = documentToken;
        Generation = generation;
        Project = project;
        ScopeStamp = scopeStamp;
        RemovedKeys = removedKeys
            .ToList()
            .AsReadOnly();
        AnalyzedRows = rows
            .ToList()
            .AsReadOnly();
        RowsByKey = AnalyzedRows
            .ToDictionary(row => row.Snapshot.Key);
    }

    public Guid DocumentToken { get; }
    public long Generation { get; }
    public ManagerProjectSnapshot Project { get; }
    public ManagerScopeStamp ScopeStamp { get; }
    public IReadOnlyList<ManagerItemKey> RemovedKeys { get; }
    public IReadOnlyList<ManagerAnalyzedRow> AnalyzedRows { get; }
    public IReadOnlyDictionary<ManagerItemKey, ManagerAnalyzedRow> RowsByKey { get; }
}

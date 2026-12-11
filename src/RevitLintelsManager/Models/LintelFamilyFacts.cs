using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Числовые факты загруженного семейства и контекст размещения.</summary>
internal sealed class LintelFamilyFacts(
    string familyId,
    IEnumerable<string> typeIds,
    int? familyLeftSign,
    IReadOnlyDictionary<LintelParameterRole, LintelParameterFact> parameters,
    long? activeWorksetId) {
    public string FamilyId { get; } = familyId;
    public FamilyOriginFacts Origin { get; set; }

    public IReadOnlyList<string> TypeIds { get; } = typeIds
        .ToList()
        .AsReadOnly();

    public int? FamilyLeftSign { get; } = familyLeftSign;

    public IReadOnlyDictionary<LintelParameterRole, LintelParameterFact> Parameters { get; } =
        new ReadOnlyDictionary<LintelParameterRole, LintelParameterFact>(
            (parameters ?? new Dictionary<LintelParameterRole, LintelParameterFact>())
            .ToDictionary(p => p.Key, p => p.Value));

    public long? ActiveWorksetId { get; } = activeWorksetId;

    /// <summary>Сверяет общие для всех проёмов входные данные подбора и размещения.</summary>
    internal bool HasSameDesignInputs(LintelFamilyFacts other) {
        return other is not null
               && FamilyId == other.FamilyId
               && FamilyLeftSign == other.FamilyLeftSign
               && ActiveWorksetId == other.ActiveWorksetId
               && TypeIds
                   .SequenceEqual(other.TypeIds)
               && Parameters.Count == other.Parameters.Count
               && Parameters
                   .All(pair =>
                       other.Parameters.TryGetValue(pair.Key, out var saved)
                       && pair.Value.Name == saved.Name
                       && pair.Value.State == saved.State);
    }
}

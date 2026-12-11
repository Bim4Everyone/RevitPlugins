using System.Collections.Generic;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Сведения из редактора семейства, зависящие от сопоставлений параметров сессии.</summary>
internal sealed class LintelDefinitionFacts(
    int? left,
    IReadOnlyDictionary<LintelParameterRole, LintelDefinitionParameter> parameters,
    bool complete,
    FamilyOriginFacts origin = default) {
    public FamilyOriginFacts Origin { get; } = origin;
    public int? Left { get; } = left;
    public IReadOnlyDictionary<LintelParameterRole, LintelDefinitionParameter> Parameters { get; } = parameters;
    public bool Complete { get; } = complete;
}

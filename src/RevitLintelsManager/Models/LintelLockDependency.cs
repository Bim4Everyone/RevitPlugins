using System.Collections.Generic;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Только значения зависимости, необходимые для проверки конкретных ссылок.</summary>
internal sealed class LintelLockDependency(
    string id,
    LintelLockDependencyKind kind,
    bool? isLocked,
    bool referencesAvailable,
    IReadOnlyList<LintelLockReference> references) {
    public string Id { get; } = id;
    public LintelLockDependencyKind Kind { get; } = kind;
    public bool? IsLocked { get; } = isLocked;
    public bool ReferencesAvailable { get; } = referencesAvailable;
    public IReadOnlyList<LintelLockReference> References { get; } = references;
}

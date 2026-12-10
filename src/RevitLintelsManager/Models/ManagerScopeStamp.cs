using System.Collections.Generic;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Исходные данные диапазона для сравнения с текущим контекстом Revit.</summary>
internal sealed class ManagerScopeStamp(ManagerScope scope, string viewUniqueId, IEnumerable<long> selection) {
    private readonly HashSet<long> _selection = new(selection);

    public ManagerScope Scope { get; } = scope;
    public string ViewUniqueId { get; } = viewUniqueId;
    public IReadOnlyCollection<long> SelectedElementIds => _selection;

    /// <summary>Проверяет совпадение вида или состава выделения без учёта порядка элементов.</summary>
    public bool Matches(ManagerScopeStamp other) {
        return Scope == other.Scope
               && (Scope != ManagerScope.View || ViewUniqueId == other.ViewUniqueId)
               && _selection.SetEquals(other._selection);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

using dosymep.WPF.ViewModels;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

/// <summary>
/// Вью модель диалога выбора столбцов списка коллизий
/// </summary>
internal class ColumnsSelectionViewModel : BaseViewModel {
    private readonly IReadOnlyList<SelectableColumnViewModel> _allColumns;

    public ColumnsSelectionViewModel(
        IReadOnlyList<ClashPropertyViewModel> properties,
        IReadOnlyCollection<string> visibleKeys) {
        if(properties is null) {
            throw new ArgumentNullException(nameof(properties));
        }
        if(visibleKeys is null) {
            throw new ArgumentNullException(nameof(visibleKeys));
        }

        _allColumns = properties
            .Select(p => p.Key == nameof(IClashViewModel.ClashName)
                ? new SelectableColumnViewModel(p, true, false)
                : new SelectableColumnViewModel(p, visibleKeys.Contains(p.Key), true))
            .ToArray();
        ClashColumns = _allColumns.Where(column => column.Property.Group == ClashPropertyGroup.Clash).ToArray();
        var elementColumns = _allColumns.Where(column => column.Property.Group != ClashPropertyGroup.Clash);
        ElementColumns = elementColumns.Where(column => !column.Property.IsElementParam).ToArray();
        ElementParamColumns = elementColumns.Where(column => column.Property.IsElementParam).ToArray();
    }

    public IReadOnlyList<SelectableColumnViewModel> ClashColumns { get; }

    public IReadOnlyList<SelectableColumnViewModel> ElementColumns { get; }

    public IReadOnlyList<SelectableColumnViewModel> ElementParamColumns { get; }

    public bool HasElementParams => ElementParamColumns.Count > 0;

    /// <summary>
    /// Ключи выбранных столбцов в порядке свойств коллизии
    /// </summary>
    public ICollection<string> GetSelectedKeys() {
        return _allColumns.Where(c => c.IsSelected).Select(c => c.Property.Key).ToArray();
    }

}

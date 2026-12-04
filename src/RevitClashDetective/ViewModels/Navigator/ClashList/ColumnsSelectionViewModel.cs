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
        ClashColumns = Get(ClashPropertyGroup.Clash, false);
        FirstElementColumns = Get(ClashPropertyGroup.FirstElement, false);
        FirstElementParamColumns = Get(ClashPropertyGroup.FirstElement, true);
        SecondElementColumns = Get(ClashPropertyGroup.SecondElement, false);
        SecondElementParamColumns = Get(ClashPropertyGroup.SecondElement, true);
    }

    public IReadOnlyList<SelectableColumnViewModel> ClashColumns { get; }

    public IReadOnlyList<SelectableColumnViewModel> FirstElementColumns { get; }

    public IReadOnlyList<SelectableColumnViewModel> FirstElementParamColumns { get; }

    public IReadOnlyList<SelectableColumnViewModel> SecondElementColumns { get; }

    public IReadOnlyList<SelectableColumnViewModel> SecondElementParamColumns { get; }

    public bool HasElementParams => FirstElementParamColumns.Count > 0;

    /// <summary>
    /// Ключи выбранных столбцов в порядке свойств коллизии
    /// </summary>
    public ICollection<string> GetSelectedKeys() {
        return _allColumns.Where(c => c.IsSelected).Select(c => c.Property.Key).ToArray();
    }

    private IReadOnlyList<SelectableColumnViewModel> Get(ClashPropertyGroup group, bool isElementParam) {
        return _allColumns
            .Where(c => c.Property.Group == group && c.Property.IsElementParam == isElementParam)
            .ToArray();
    }
}

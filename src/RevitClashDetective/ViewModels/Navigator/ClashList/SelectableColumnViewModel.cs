using System;

using dosymep.WPF.ViewModels;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

internal class SelectableColumnViewModel : BaseViewModel {
    private bool _isSelected;

    public SelectableColumnViewModel(ClashPropertyViewModel property, bool isSelected, bool isEnabled) {
        Property = property ?? throw new ArgumentNullException(nameof(property));
        _isSelected = isSelected;
        IsEnabled = isEnabled;
    }

    public ClashPropertyViewModel Property { get; }

    public bool IsEnabled { get; }

    public bool IsSelected {
        get => _isSelected;
        set => RaiseAndSetIfChanged(ref _isSelected, value);
    }
}

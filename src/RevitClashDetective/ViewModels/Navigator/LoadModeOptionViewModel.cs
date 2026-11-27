using System;

using dosymep.WPF.ViewModels;

namespace RevitClashDetective.ViewModels.Navigator;

internal class LoadModeOptionViewModel : BaseViewModel {
    private bool _isSelected;

    public LoadModeOptionViewModel(ReportsLoadMode mode, string name) {
        if(string.IsNullOrWhiteSpace(name)) {
            throw new ArgumentException(nameof(name));
        }

        Mode = mode;
        Name = name;
    }

    public ReportsLoadMode Mode { get; }

    public string Name { get; }

    public bool IsSelected {
        get => _isSelected;
        set => RaiseAndSetIfChanged(ref _isSelected, value);
    }
}

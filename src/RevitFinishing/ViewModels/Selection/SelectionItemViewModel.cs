using dosymep.WPF.ViewModels;

namespace RevitFinishing.ViewModels.Selection;

internal class SelectionItemViewModel(string name) : BaseViewModel {
    private bool _isChecked;

    public string Name { get; } = name;

    public bool IsChecked {
        get => _isChecked;
        set => RaiseAndSetIfChanged(ref _isChecked, value);
    }
}

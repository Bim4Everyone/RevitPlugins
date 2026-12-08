namespace RevitLintelsManager.ViewModels;

internal class ItemCheckViewModel(string name, bool isChecked = false) : ItemViewModel(name) {
    private bool _isChecked = isChecked;
    
    public bool IsChecked {
        get => _isChecked;
        set => RaiseAndSetIfChanged(ref _isChecked, value);
    }
}

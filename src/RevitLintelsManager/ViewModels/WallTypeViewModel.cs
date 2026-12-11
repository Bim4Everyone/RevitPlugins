namespace RevitLintelsManager.ViewModels;

internal class WallTypeViewModel(string name) : ItemCheckViewModel(name) {
    private bool _isAvailable = true;

    public bool IsAvailable {
        get => _isAvailable;
        set => RaiseAndSetIfChanged(ref _isAvailable, value);
    }
}

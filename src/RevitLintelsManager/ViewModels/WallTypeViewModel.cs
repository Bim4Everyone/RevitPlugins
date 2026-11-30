namespace RevitLintelsManager.ViewModels;

internal class WallTypeViewModel : ItemCheckViewModel {
    private bool _isAvailable = true;

    public bool IsAvailable {
        get => _isAvailable;
        set => RaiseAndSetIfChanged(ref _isAvailable, value);
    }
}

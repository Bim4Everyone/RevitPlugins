using dosymep.WPF.ViewModels;

namespace RevitSpatialDiagnostics.ViewModels;

/// <summary>Одно доступное значение параметра «Секция».</summary>
internal class SectionFilterViewModel(string name, Action refresh) : BaseViewModel {
    private readonly Action _refresh = refresh;
    private bool _isChecked = true;

    public string Name { get; } = name;

    public bool IsChecked {
        get => _isChecked;
        set {
            if(value != _isChecked) {
                RaiseAndSetIfChanged(ref _isChecked, value);
                _refresh();
            }
        }
    }
}

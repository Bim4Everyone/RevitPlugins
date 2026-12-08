using dosymep.WPF.ViewModels;

namespace RevitLintelsManager.ViewModels;

internal class ItemViewModel(string name) : BaseViewModel {

    public string Name { get; } = name;
}

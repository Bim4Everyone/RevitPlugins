using dosymep.Bim4Everyone;

namespace RevitLintelsManager.ViewModels;

internal class ParamViewModel(string name, RevitParam revitParam = null) : ItemViewModel(name) {

    public RevitParam RevitParam { get; } = revitParam;
}

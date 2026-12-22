using Autodesk.Revit.DB;

using dosymep.SimpleServices;

using RevitFinishing.ViewModels.Selection;

namespace RevitFinishing.ViewModels;
internal abstract class SelectionElementVM : SelectionItemViewModel {
    private readonly BuiltInParameter _bltnParam;
    private readonly bool _isEmpty;

    protected SelectionElementVM(string name, BuiltInParameter bltnParam, ILocalizationService localizationService)
        : base(GetDisplayName(name, localizationService)) {
        _isEmpty = string.IsNullOrEmpty(name);
        _bltnParam = bltnParam;
    }

    /// <summary>Создаёт фильтр по исходному значению параметра помещения.</summary>
    public virtual ElementParameterFilter GetParameterFilter() {
        var paramId = new ElementId(_bltnParam);
        FilterRule filterRule;

        if(_isEmpty) {
            filterRule = ParameterFilterRuleFactory.CreateHasNoValueParameterRule(paramId);
        } else {
            var valueProvider = new ParameterValueProvider(paramId);
            var ruleEvaluator = new FilterStringEquals();
            filterRule = new FilterStringRule(valueProvider, ruleEvaluator, Name);
        }

        return new ElementParameterFilter(filterRule);
    }

    // Показывает пустое значение параметра под локализованным именем.
    private static string GetDisplayName(string name, ILocalizationService localizationService) {
        return string.IsNullOrEmpty(name) ? localizationService.GetLocalizedString("ErrorsWindow.WithoutValue") : name;
    }
}

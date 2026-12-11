using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;

using dosymep.WPF.ViewModels;

using RevitLintelsManager.Models.Rules;

namespace RevitLintelsManager.ViewModels;

internal class LintelConfigRuleViewModel(string name, bool isReadOnly) : BaseViewModel {
    private LintelPlaceRuleViewModel _selectedRule;

    public ObservableCollection<LintelPlaceRuleViewModel> PlaceRules { get; } = [];
    public bool IsReadOnly { get; } = isReadOnly;
    public bool IsDirty { get; set; }
    public string Name { get; } = name;

    public LintelPlaceRuleViewModel SelectedRule {
        get => _selectedRule;
        set {
            RaiseAndSetIfChanged(ref _selectedRule, value);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Собирает конфигурацию правил из редактируемых групп.</summary>
    public LintelConfigRule GetConfig() {
        return new LintelConfigRule(
            Name,
            PlaceRules
                .Select(rule => rule.GetRule())
                .ToArray());
    }
}

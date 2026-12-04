using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;

using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

internal class ClashFilterViewModel : BaseViewModel {
    private readonly ILocalizationService _localization;
    private IReadOnlyList<ClashPropertyViewModel> _properties;
    private bool _matchAll = true;

    public ClashFilterViewModel(IReadOnlyList<ClashPropertyViewModel> properties, ILocalizationService localization) {
        _properties = properties;
        _localization = localization;
        Operators = Enum.GetValues(typeof(ClashFilterOperator)).Cast<ClashFilterOperator>()
            .Select(op => new ClashFilterOperatorViewModel(
                op, localization.GetLocalizedString($"ClashFilterOperator.{op}")))
            .ToArray();
        AddRuleCommand = RelayCommand.Create(() => Rules.Add(new ClashFilterRuleViewModel(_properties, Operators)));
        RemoveRuleCommand = RelayCommand.Create<ClashFilterRuleViewModel>(rule => { Rules.Remove(rule); });
    }

    public ObservableCollection<ClashFilterRuleViewModel> Rules { get; } = [];
    public IReadOnlyList<ClashFilterOperatorViewModel> Operators { get; }
    public ICommand AddRuleCommand { get; }
    public ICommand RemoveRuleCommand { get; }

    public bool MatchAll {
        get => _matchAll;
        set => RaiseAndSetIfChanged(ref _matchAll, value);
    }

    public int ActiveRuleCount => Rules.Count(rule => rule.IsActive);
    public bool IsEmpty => ActiveRuleCount == 0;

    public bool IsMatch(IClashViewModel clash) {
        bool hasActiveRule = false;
        foreach(var rule in Rules.Where(rule => rule.IsActive)) {
            hasActiveRule = true;
            if(rule.IsMatch(clash) != MatchAll) {
                return !MatchAll;
            }
        }

        return MatchAll || !hasActiveRule;
    }

    public string GetSummary() {
        string conjunction = _localization.GetLocalizedString(MatchAll ? "FilterDialog.And" : "FilterDialog.Or");
        return string.Join($" {conjunction} ", Rules.Where(rule => rule.IsActive)
            .Select(rule => $"{rule.SelectedProperty.DisplayName} {rule.SelectedOperator.Name} «{rule.Value}»"));
    }

    public ClashFilterViewModel Copy() {
        var copy = new ClashFilterViewModel(_properties, _localization) { MatchAll = MatchAll };
        foreach(var rule in Rules) {
            copy.Rules.Add(new ClashFilterRuleViewModel(_properties, copy.Operators) {
                SelectedProperty = rule.SelectedProperty,
                SelectedOperator = copy.Operators.First(op => op.Operator == rule.SelectedOperator.Operator),
                Value = rule.Value
            });
        }

        return copy;
    }

    public void RemoveRulesWithout(IReadOnlyList<ClashPropertyViewModel> properties) {
        _properties = properties;
        var retained = Rules.Where(rule => properties.Contains(rule.SelectedProperty))
            .Select(rule => new ClashFilterRuleViewModel(properties, Operators) {
                SelectedProperty = properties.First(property => property.Equals(rule.SelectedProperty)),
                SelectedOperator = rule.SelectedOperator,
                Value = rule.Value
            }).ToArray();
        Rules.Clear();
        foreach(var rule in retained) {
            Rules.Add(rule);
        }
    }
}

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
    private readonly IReadOnlyList<ClashPropertyViewModel> _properties;
    private bool _matchAll;

    public ClashFilterViewModel(
        IReadOnlyList<ClashPropertyViewModel> properties,
        ILocalizationService localization,
        ClashFilter filter) {
        _properties = properties;
        _matchAll = filter.MatchAll;
        Operators = Enum.GetValues(typeof(ClashFilterOperator)).Cast<ClashFilterOperator>()
            .Select(op => new ClashFilterOperatorViewModel(
                op,
                localization.GetLocalizedString($"{nameof(ClashFilterOperator)}.{op}")))
            .ToArray();
        foreach(var rule in filter.Rules) {
            Rules.Add(new ClashFilterRuleViewModel(_properties, Operators) {
                SelectedProperty = _properties.FirstOrDefault(property => property.Key == rule.PropertyKey),
                SelectedOperator = Operators.FirstOrDefault(option => option.Operator == rule.Operator),
                Value = rule.Value
            });
        }

        if(Rules.Count == 0) {
            AddRule();
        }

        AddRuleCommand = RelayCommand.Create(AddRule);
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

    public ClashFilterRule[] GetRules() {
        return Rules.Select(rule => rule.GetRule()).ToArray();
    }

    private void AddRule() {
        Rules.Add(new ClashFilterRuleViewModel(_properties, Operators) {
            SelectedProperty = _properties.First(property => property.Key == nameof(IClashViewModel.FirstCategory)),
            SelectedOperator = Operators[0]
        });
    }
}

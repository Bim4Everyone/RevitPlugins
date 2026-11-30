using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Data;

using dosymep.WPF.ViewModels;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

internal class ClashFilterRuleViewModel : BaseViewModel {
    private ClashPropertyViewModel _selectedProperty;
    private ClashFilterOperatorViewModel _selectedOperator;
    private string _value;

    public ClashFilterRuleViewModel(
        IReadOnlyList<ClashPropertyViewModel> properties,
        IReadOnlyList<ClashFilterOperatorViewModel> operators) {
        PropertyOptions = new CollectionViewSource { Source = properties };
        PropertyOptions.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ClashPropertyViewModel.GroupName)));
        Operators = operators;
        SelectedProperty = properties.First(p => p.Key == nameof(IClashViewModel.FirstCategory));
        SelectedOperator = operators[0];
    }

    public CollectionViewSource PropertyOptions { get; }
    public IReadOnlyList<ClashFilterOperatorViewModel> Operators { get; }

    public ClashPropertyViewModel SelectedProperty {
        get => _selectedProperty;
        set => RaiseAndSetIfChanged(ref _selectedProperty, value);
    }

    public ClashFilterOperatorViewModel SelectedOperator {
        get => _selectedOperator;
        set => RaiseAndSetIfChanged(ref _selectedOperator, value);
    }

    public string Value {
        get => _value;
        set => RaiseAndSetIfChanged(ref _value, value);
    }

    public bool IsActive => SelectedProperty is not null && SelectedOperator is not null
        && (!string.IsNullOrWhiteSpace(Value)
            || SelectedOperator.Operator is ClashFilterOperator.Equals or ClashFilterOperator.NotEquals);

    public bool IsMatch(IClashViewModel clash) {
        string text = SelectedProperty.GetText(clash);
        string value = Value ?? string.Empty;
        const StringComparison comparison = StringComparison.CurrentCultureIgnoreCase;
        return SelectedOperator.Operator switch {
            ClashFilterOperator.Contains => text.IndexOf(value, comparison) >= 0,
            ClashFilterOperator.NotContains => text.IndexOf(value, comparison) < 0,
            ClashFilterOperator.Equals => text.Equals(value, comparison),
            ClashFilterOperator.NotEquals => !text.Equals(value, comparison),
            ClashFilterOperator.StartsWith => text.StartsWith(value, comparison),
            _ => throw new InvalidOperationException()
        };
    }
}

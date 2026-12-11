using System.Collections.Generic;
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
        Operators = operators;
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

    public ClashFilterRule GetRule() {
        return new ClashFilterRule(SelectedProperty?.Key, SelectedOperator?.Operator, Value);
    }
}

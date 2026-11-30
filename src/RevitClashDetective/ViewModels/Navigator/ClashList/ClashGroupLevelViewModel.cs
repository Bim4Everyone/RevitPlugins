using System.Collections.Generic;
using System.Windows.Data;

using dosymep.WPF.ViewModels;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

internal class ClashGroupLevelViewModel : BaseViewModel {
    private ClashPropertyViewModel _selectedProperty;

    public ClashGroupLevelViewModel(IReadOnlyList<ClashPropertyViewModel> available, ClashPropertyViewModel selected) {
        PropertyOptions = new CollectionViewSource { Source = available };
        PropertyOptions.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ClashPropertyViewModel.GroupName)));
        _selectedProperty = selected;
    }

    public CollectionViewSource PropertyOptions { get; }

    public ClashPropertyViewModel SelectedProperty {
        get => _selectedProperty;
        set => RaiseAndSetIfChanged(ref _selectedProperty, value);
    }
}

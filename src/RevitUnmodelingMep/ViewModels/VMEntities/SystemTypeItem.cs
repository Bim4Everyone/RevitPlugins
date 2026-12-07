using System.Collections.ObjectModel;

using dosymep.WPF.ViewModels;

namespace RevitUnmodelingMep.ViewModels;

internal class SystemTypeItem : BaseViewModel {
    private string _name;
    private ObservableCollection<ConfigAssignmentItem> _configs;

    public string Name {
        get => _name;
        set => RaiseAndSetIfChanged(ref _name, value);
    }

    public int Id { get; set; }

    public ObservableCollection<ConfigAssignmentItem> Configs {
        get => _configs;
        set => RaiseAndSetIfChanged(ref _configs, value);
    }
}

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;

using dosymep.WPF.Commands;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

internal class ClashGroupingViewModel {
    private readonly IReadOnlyList<ClashPropertyViewModel> _available;

    public ClashGroupingViewModel(
        IReadOnlyList<ClashPropertyViewModel> available,
        IEnumerable<ClashPropertyViewModel> selected) {
        _available = available;
        Levels = new ObservableCollection<ClashGroupLevelViewModel>(
            selected.Select(property => new ClashGroupLevelViewModel(_available, property)));
        AddLevelCommand = RelayCommand.Create(AddLevel, () => GetSelected().Count < _available.Count);
        RemoveLevelCommand = RelayCommand.Create<ClashGroupLevelViewModel>(level => { Levels.Remove(level); });
        MoveUpCommand = RelayCommand.Create<ClashGroupLevelViewModel>(level => Move(level, -1),
            level => Levels.IndexOf(level) > 0);
        MoveDownCommand = RelayCommand.Create<ClashGroupLevelViewModel>(level => Move(level, 1),
            level => level is not null && Levels.IndexOf(level) < Levels.Count - 1);
        Levels.CollectionChanged += (_, _) => CommandManager.InvalidateRequerySuggested();
    }

    public ObservableCollection<ClashGroupLevelViewModel> Levels { get; }
    public ICommand AddLevelCommand { get; }
    public ICommand RemoveLevelCommand { get; }
    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }

    public IReadOnlyList<ClashPropertyViewModel> GetSelected() {
        return Levels.Select(level => level.SelectedProperty)
            .Where(property => property is not null)
            .Distinct()
            .ToArray();
    }

    private void AddLevel() {
        var selected = GetSelected();
        var property = _available.FirstOrDefault(item => !selected.Contains(item));
        Levels.Add(new ClashGroupLevelViewModel(_available, property));
    }

    private void Move(ClashGroupLevelViewModel level, int offset) {
        int index = Levels.IndexOf(level);
        Levels.Move(index, index + offset);
    }
}

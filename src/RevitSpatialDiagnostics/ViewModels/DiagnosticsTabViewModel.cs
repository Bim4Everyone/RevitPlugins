using System.Collections.Generic;
using System.Linq;

using dosymep.WPF.ViewModels;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.ViewModels;

/// <summary>Сохраняет группы и выбор при переключении вкладок.</summary>
internal class DiagnosticsTabViewModel(string title, bool isRooms = false) : BaseViewModel {
    private readonly List<SpatialGroupViewModel> _groups = [];
    private SpatialGroupViewModel? _activeGroup;
    private bool _updating;
    private SpatialItem? _current;
    private IReadOnlyList<BaseViewModel> _sections = [];

    public string Title { get; } = title;
    public IReadOnlyList<SpatialGroupViewModel> Groups => _groups;
    public bool HasSingleRoomGroup => isRooms && Groups.Count == 1;

    public SpatialItem? Current {
        get => _current;
        private set => RaiseAndSetIfChanged(ref _current, value);
    }

    public IReadOnlyList<BaseViewModel> Sections {
        get => _sections;
        private set => RaiseAndSetIfChanged(ref _sections, value);
    }

    /// <summary>Добавляет группу, выделенную в модели или первую в списке раскрывает сразу.</summary>
    public SpatialGroupViewModel AddGroup(string name, IEnumerable<SpatialItem> items, bool isModelSelection = false) {
        var group = new SpatialGroupViewModel(name, items, isModelSelection, SelectGroup) {
            IsExpanded = isModelSelection || _groups.Count == 0
        };
        _groups.Add(group);
        RaisePropertyChanged(nameof(HasSingleRoomGroup));
        return group;
    }

    /// <summary>Обновляет обе группы помещений и сохраняет фокус на уцелевшей проблеме выбранной строки.</summary>
    public void UpdateRooms(IReadOnlyList<SpatialItem> rooms) {
        _updating = true;
        try {
            foreach(var group in _groups) {
                group.UpdateRows(rooms.Where(room => room.IsSelectedInModel == group.IsModelSelection));
            }
        } finally {
            _updating = false;
        }

        var next = _activeGroup?.Selected;
        if(Current == next) {
            return;
        }

        var previous = Sections
            .OfType<ContourViewModel>()
            .FirstOrDefault();
        Current = next;
        Sections = next == null ? [] : [CreateContour(next, previous)];
    }

    // Старые запросы луп и списки планов относятся только к старому снимку.
    private static ContourViewModel CreateContour(SpatialItem item, ContourViewModel? previous) {
        var section = new ContourViewModel(item);
        if(previous != null && previous.Item.UniqueId == item.UniqueId) {
            int? number = previous.SelectedIssue?.Number;
            var saved = item.Issues?.FirstOrDefault(issue => issue.Number == number);
            section.SelectedIssue = saved ?? section.SelectedIssue;
        }

        return section;
    }

    // Синхронизирует таблицы и предотвращает одновременное выделение двух объектов.
    private void SelectGroup(SpatialGroupViewModel group) {
        if(_updating || (group.Selected == null && group != _activeGroup)) {
            return;
        }

        if(group.Selected != null) {
            foreach(var other in _groups) {
                if(other != group) {
                    other.ClearSelection();
                }
            }

            _activeGroup = group;
        }

        Current = group.Selected;
        Sections = Current == null ? [] : [new ContourViewModel(Current)];
    }
}

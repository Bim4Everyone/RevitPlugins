using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Data;
using System.Windows.Input;

using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.ViewModels;

/// <summary>Раскрывающаяся группа со своим поиском и выбором секций.</summary>
internal class SpatialGroupViewModel : BaseViewModel {
    private readonly Action<SpatialGroupViewModel> _onSelectionChanged;
    private readonly List<SpatialItem> _items = [];
    private IReadOnlyList<SectionFilterViewModel> _sections = [];
    private SpatialItem? _selected;
    private SpatialItem? _filteredOut;
    private string _search = string.Empty;
    private bool _isExpanded;

    /// <summary>Создаёт независимое представление списка для одной группы.</summary>
    public SpatialGroupViewModel(
        string title,
        IEnumerable<SpatialItem> items,
        bool isModelSelection,
        Action<SpatialGroupViewModel> onSelectionChanged) {
        Title = title;
        IsModelSelection = isModelSelection;
        _onSelectionChanged = onSelectionChanged;
        Rows = CreateRows(items);
        ResetCommand = RelayCommand.Create(Reset);
    }

    public string Title { get; }
    public bool IsModelSelection { get; }
    public ListCollectionView Rows { get; }
    public IReadOnlyList<SectionFilterViewModel> Sections {
        get => _sections;
        private set => RaiseAndSetIfChanged(ref _sections, value);
    }

    public ICommand ResetCommand { get; }
    public bool IsFiltered => Sections.Any(section => !section.IsChecked);
    public int Count => Rows.Count;

    public bool IsExpanded {
        get => _isExpanded;
        set => RaiseAndSetIfChanged(ref _isExpanded, value);
    }

    public string Search {
        get => _search;
        set {
            if(_search != value) {
                RaiseAndSetIfChanged(ref _search, value);
                Refresh();
            }
        }
    }

    public SpatialItem? Selected {
        get => _selected;
        set {
            if(_selected != value) {
                RaiseAndSetIfChanged(ref _selected, value);
                _onSelectionChanged(this);
            }
        }
    }

    /// <summary>Обновляет данные без замены представления, поиска, сортировки и свёрнутых групп.</summary>
    public void UpdateRows(IEnumerable<SpatialItem> items) {
        var next = items.ToList();
        if(_items.SequenceEqual(next)) {
            return;
        }

        string? key = (Selected ?? _filteredOut)?.UniqueId;
        _items.Clear();
        _items.AddRange(next);
        Sections = GetSections();
        Rows.Refresh();
        var previous = _items.FirstOrDefault(item => item.UniqueId == key);
        _filteredOut = previous != null && !Rows.Contains(previous) ? previous : null;
        Selected = _filteredOut == null ? previous : null;
        RaisePropertyChanged(nameof(Count));
        RaisePropertyChanged(nameof(IsFiltered));
    }

    /// <summary>Сбрасывает выбор при переходе к объекту другой группы.</summary>
    public void ClearSelection() {
        _filteredOut = null;
        RaiseAndSetIfChanged(ref _selected, null, nameof(Selected));
    }

    // Сохраняет список значений параметра до применения фильтров.
    private ListCollectionView CreateRows(IEnumerable<SpatialItem> items) {
        _items.AddRange(items);
        Sections = GetSections();
        return new ListCollectionView(_items) { Filter = Matches };
    }

    // Сохраняет выбор существующих секций при переименовании, добавлении и удалении помещений.
    private IReadOnlyList<SectionFilterViewModel> GetSections() {
        var current = Sections.ToDictionary(section => section.Name);
        return _items
            .Select(item => item.Section)
            .Distinct()
            .OrderBy(name => name)
            .Select(name => current.TryGetValue(name, out var old) ? old : new SectionFilterViewModel(name, Refresh))
            .ToArray();
    }

    // Объединяет отмеченные секции и применяет поиск по полям строки.
    private bool Matches(object value) {
        var item = (SpatialItem) value;
        if(!Sections.Any(section => section.IsChecked && section.Name == item.Section)) {
            return false;
        }

        string term = Search.Trim();
        const StringComparison comparison = StringComparison.CurrentCultureIgnoreCase;
        return term.Length == 0
            || item.Number.IndexOf(term, comparison) >= 0
            || item.Id.IndexOf(term, comparison) >= 0
            || item.Name.IndexOf(term, comparison) >= 0
            || item.Level.IndexOf(term, comparison) >= 0
            || item.Phase.IndexOf(term, comparison) >= 0;
    }

    // Восстанавливает скрытую строку только пока пользователь не выбрал другую.
    private void Refresh() {
        var previous = Selected ?? _filteredOut;
        Rows.Refresh();
        RaisePropertyChanged(nameof(Count));
        RaisePropertyChanged(nameof(IsFiltered));
        if(previous != null) {
            _filteredOut = Rows.Contains(previous) ? null : previous;
            Selected = _filteredOut == null ? previous : null;
        }
    }

    // Восстанавливает исходное содержимое группы.
    private void Reset() {
        Search = string.Empty;
        foreach(var section in Sections) {
            section.IsChecked = true;
        }
    }
}

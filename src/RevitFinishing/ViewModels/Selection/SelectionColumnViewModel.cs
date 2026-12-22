using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;

using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

namespace RevitFinishing.ViewModels.Selection;

internal class SelectionColumnViewModel<T> : BaseViewModel where T : SelectionItemViewModel {
    private ReadOnlyCollection<T> _items = new([]);
    private ReadOnlyCollection<T> _visibleItems = new([]);
    private string _searchText = string.Empty;
    private T _anchor;

    /// <summary>Создаёт независимые команды выбора для одной колонки.</summary>
    public SelectionColumnViewModel() {
        SelectAllCommand = RelayCommand.Create(() => SetVisibleSelection(true), HasVisibleItems);
        ClearSelectionCommand = RelayCommand.Create(() => SetVisibleSelection(false), HasVisibleItems);
        ItemClickCommand = RelayCommand.Create<T>(OnItemClick);
    }

    public ICommand SelectAllCommand { get; }
    public ICommand ClearSelectionCommand { get; }
    public ICommand ItemClickCommand { get; }
    public IEnumerable<T> SelectedItems => Items.Where(item => item.IsChecked);
    public bool AllChecked => HasVisibleItems() && VisibleItems.All(item => item.IsChecked);
    public bool NoneChecked => HasVisibleItems() && VisibleItems.All(item => !item.IsChecked);

    public ReadOnlyCollection<T> Items {
        get => _items;
        private set => RaiseAndSetIfChanged(ref _items, value);
    }

    public ReadOnlyCollection<T> VisibleItems {
        get => _visibleItems;
        private set => RaiseAndSetIfChanged(ref _visibleItems, value);
    }

    public string SearchText {
        get => _searchText;
        set {
            if(_searchText == value) {
                return;
            }

            RaiseAndSetIfChanged(ref _searchText, value);
            RefreshFilter();
        }
    }

    /// <summary>Заменяет строки при смене стадии и сбрасывает поиск и начало диапазона.</summary>
    public void SetItems(IEnumerable<T> items, Func<T, bool> isChecked) {
        var rows = items.ToList();
        foreach(var item in rows) {
            item.IsChecked = isChecked(item);
        }

        Items = rows.AsReadOnly();
        RaiseAndSetIfChanged(ref _searchText, string.Empty, nameof(SearchText));
        RefreshFilter();
    }

    // Фильтрует ссылки на исходные строки, сохраняя отметки скрытых элементов.
    private void RefreshFilter() {
        _anchor = null;
        string search = SearchText?.Trim() ?? string.Empty;
        VisibleItems = search.Length == 0
            ? Items
            : Items
                .Where(item => item.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList()
                .AsReadOnly();
        UpdateSelectionState();
    }

    // Отключает обе команды для пустой выдачи.
    private bool HasVisibleItems() {
        return VisibleItems.Count > 0;
    }

    // Применяет отметку только к результатам текущего поиска.
    private void SetVisibleSelection(bool isChecked) {
        _anchor = null;
        foreach(var item in VisibleItems) {
            item.IsChecked = isChecked;
        }

        UpdateSelectionState();
    }

    // Обычное нажатие задаёт начало диапазона после переключения флажка привязкой WPF.
    private void OnItemClick(T item) {
        if(_anchor != null && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) {
            SelectRange(item);
        } else {
            _anchor = item;
        }

        UpdateSelectionState();
    }

    // Переносит состояние первой отметки на видимые строки в обоих направлениях.
    private void SelectRange(T item) {
        int start = VisibleItems.IndexOf(_anchor);
        int end = VisibleItems.IndexOf(item);
        if(start < 0 || end < 0) {
            return;
        }

        for(int index = Math.Min(start, end); index <= Math.Max(start, end); index++) {
            VisibleItems[index].IsChecked = _anchor.IsChecked;
        }
    }

    // Синхронизирует индикаторы массового выбора с видимыми флажками.
    private void UpdateSelectionState() {
        RaisePropertyChanged(nameof(SelectedItems));
        RaisePropertyChanged(nameof(AllChecked));
        RaisePropertyChanged(nameof(NoneChecked));
        CommandManager.InvalidateRequerySuggested();
    }
}

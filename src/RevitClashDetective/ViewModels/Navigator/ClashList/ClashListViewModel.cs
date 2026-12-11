using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Input;

using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitClashDetective.Models;
using RevitClashDetective.Services;
using RevitClashDetective.Views.Navigator;

using Wpf.Ui;
using Wpf.Ui.Controls;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

/// <summary>
/// Вью модель отображения списка коллизий: столбцы, поиск, фильтр и группировка
/// </summary>
internal class ClashListViewModel : BaseViewModel {
    private readonly ILocalizationService _localization;
    private readonly IContentDialogService _contentDialogService;
    private readonly ClashPropertiesProvider _propertiesProvider;
    private readonly SettingsConfig _settingsConfig;
    private readonly string[] _defaultColumnKeys = [
        nameof(IClashViewModel.ClashName),
        nameof(IClashViewModel.ClashStatus),
        nameof(IClashViewModel.Comments)
    ];
    private readonly DelayAction _searchDelay;
    private IReadOnlyDictionary<string, ClashPropertyViewModel> _propertiesByKey;
    private ClashFilter _filter;
    private string[] _groupingKeys = [];
    private string[] _visibleColumnKeys = [];
    private string _searchText;
    private int _visibleClashesCount;

    public ClashListViewModel(
        ILocalizationService localization,
        IContentDialogService contentDialogService,
        ClashPropertiesProvider propertiesProvider,
        SettingsConfig settingsConfig) {
        if(settingsConfig is null) {
            throw new ArgumentNullException(nameof(settingsConfig));
        }

        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _contentDialogService = contentDialogService
            ?? throw new ArgumentNullException(nameof(contentDialogService));
        _propertiesProvider = propertiesProvider ?? throw new ArgumentNullException(nameof(propertiesProvider));
        _settingsConfig = settingsConfig;
        OpenColumnsDialogCommand = RelayCommand.CreateAsync(OpenColumnsDialogAsync);
        Properties = _propertiesProvider.GetProperties(settingsConfig.ParamNames);
        _propertiesByKey = Properties.ToDictionary(property => property.Key);
        SetVisibleColumns(settingsConfig.VisibleClashColumnKeys ?? _defaultColumnKeys);
        _filter = new ClashFilter(matchAll: true, [], _propertiesByKey);
        Clashes.Filter += (_, e) => e.Accepted = e.Item is IClashViewModel clash
            && MatchesSearch(clash) && _filter.IsMatch(clash);
        _searchDelay = new DelayAction(300, RefreshView);
        OpenFilterDialogCommand = RelayCommand.CreateAsync(OpenFilterDialogAsync);
        OpenGroupingDialogCommand = RelayCommand.CreateAsync(OpenGroupingDialogAsync);
        SetSource(Array.Empty<IClashViewModel>());
    }

    public ICommand OpenColumnsDialogCommand { get; }
    public ICommand OpenFilterDialogCommand { get; }
    public ICommand OpenGroupingDialogCommand { get; }
    public int GroupingCount => _groupingKeys.Length;
    public bool HasGrouping => GroupingCount > 0;
    public bool HasListOptions => HasFilter || HasGrouping;
    public CollectionViewSource Clashes { get; } = new();
    public bool HasFilter => ActiveRuleCount > 0;
    public int ActiveRuleCount => _filter.ActiveRuleCount;
    public IReadOnlyList<string> VisibleColumnKeys => _visibleColumnKeys;
    public int VisibleColumnCount => _visibleColumnKeys.Length;
    public bool HasCustomColumns => !_visibleColumnKeys.SequenceEqual(_defaultColumnKeys);

    public IReadOnlyList<ClashPropertyViewModel> Properties { get; private set; }

    public int VisibleClashesCount {
        get => _visibleClashesCount;
        private set => RaiseAndSetIfChanged(ref _visibleClashesCount, value);
    }

    public string SearchText {
        get => _searchText;
        set {
            if(_searchText == value) {
                return;
            }

            RaiseAndSetIfChanged(ref _searchText, value);
            _searchDelay.Action();
        }
    }

    public void SetSource(ICollection<IClashViewModel> clashes) {
        CommitEdit();
        using(Clashes.DeferRefresh()) {
            UpdateGroups();
            Clashes.Source = clashes;
        }
        UpdateVisibleCount();
    }

    public void RefreshView() {
        CommitEdit();
        if(!UpdateGroups()) {
            Clashes.View?.Refresh();
        }
        UpdateVisibleCount();
    }

    public void RefreshAfterClashChange(string propertyName) {
        string propertyKey = propertyName == $"{nameof(IClashViewModel.Comments)}.Count"
            ? nameof(IClashViewModel.Comments)
            : propertyName;
        if(!string.IsNullOrWhiteSpace(SearchText)
            || _groupingKeys.Contains(propertyKey)
            || _filter.UsesProperty(propertyKey)
            || Clashes.View?.SortDescriptions.Any(sort => sort.PropertyName == propertyName) == true) {
            _searchDelay.Action();
        }
    }

    /// <summary>
    /// Пересоздает свойства коллизий по новому списку дополнительных параметров
    /// и убирает настройки списка, которые ссылаются на удаленные параметры
    /// </summary>
    public void ResetProperties(string[] paramNames, Action updateParameterValues) {
        var source = Clashes.Source as ICollection<IClashViewModel>;
        var oldParameters = Properties.Where(property => property.IsElementParam)
            .ToDictionary(property => property.PropertyPath, property => property.Key);
        var sortDescriptions = Clashes.View?.SortDescriptions.ToArray() ?? [];
        var properties = _propertiesProvider.GetProperties(paramNames);
        var byKey = properties.ToDictionary(property => property.Key);
        var rules = _filter.Rules.Where(rule => rule.PropertyKey is not null && byKey.ContainsKey(rule.PropertyKey));

        CommitEdit();
        Clashes.Source = null;
        try {
            updateParameterValues.Invoke();
            Properties = properties;
            _propertiesByKey = byKey;
            _groupingKeys = _groupingKeys.Where(byKey.ContainsKey).ToArray();
            _filter = new ClashFilter(_filter.MatchAll, rules.ToArray(), byKey);
            RaisePropertyChanged(nameof(Properties));
            SetVisibleColumns(VisibleColumnKeys);
            NotifyListOptions();
        } finally {
            SetSource(source ?? Array.Empty<IClashViewModel>());
            RestoreSorting(sortDescriptions, oldParameters);
        }
    }

    private bool UpdateGroups() {
        var paths = _groupingKeys.Select(key => _propertiesByKey[key].PropertyPath).ToArray();
        var existingPaths = Clashes.GroupDescriptions.OfType<PropertyGroupDescription>()
            .Select(group => group.PropertyName);
        if(paths.SequenceEqual(existingPaths)) {
            return false;
        }

        using(Clashes.DeferRefresh()) {
            Clashes.GroupDescriptions.Clear();
            foreach(string path in paths) {
                var group = new PropertyGroupDescription(path);
                group.SortDescriptions.Add(
                    new SortDescription(nameof(CollectionViewGroup.Name), ListSortDirection.Ascending));
                Clashes.GroupDescriptions.Add(group);
            }
        }

        return true;
    }

    private async Task OpenGroupingDialogAsync() {
        var available = Properties.Where(property => property.CanGroup).ToArray();
        string[] selected = HasGrouping
            ? _groupingKeys
            : [nameof(IClashViewModel.FirstDocumentName), nameof(IClashViewModel.FirstCategory)];
        var draft = new ClashGroupingViewModel(available, selected.Select(key => _propertiesByKey[key]));
        var result = await new GroupingDialog(draft, _contentDialogService).ShowAsync();
        if(result == ContentDialogResult.Primary) {
            _groupingKeys = draft.GetSelected().Select(property => property.Key).ToArray();
        } else if(result == ContentDialogResult.Secondary) {
            _groupingKeys = [];
        } else {
            return;
        }
        NotifyListOptions();
        RefreshView();
    }

    private void CommitEdit() {
        if(Clashes.View is IEditableCollectionView { IsEditingItem: true } editableView) {
            editableView.CommitEdit();
        }
    }

    private void UpdateVisibleCount() {
        VisibleClashesCount = Clashes.View is ListCollectionView view ? view.Count : 0;
    }

    private bool MatchesSearch(IClashViewModel clash) {
        string query = SearchText?.Trim();
        return string.IsNullOrEmpty(query)
            || Properties.Any(property => property.GetText(clash)
                .IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)
            || clash.Comments.Any(comment =>
                comment.Body?.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
    }

    private async Task OpenFilterDialogAsync() {
        var draft = new ClashFilterViewModel(Properties, _localization, _filter);
        var result = await new FilterDialog(draft, _contentDialogService).ShowAsync();
        if(result == ContentDialogResult.Primary) {
            _filter = new ClashFilter(draft.MatchAll, draft.GetRules(), _propertiesByKey);
        } else if(result == ContentDialogResult.Secondary) {
            _filter = new ClashFilter(matchAll: true, [], _propertiesByKey);
        } else {
            return;
        }
        NotifyListOptions();
        RefreshView();
    }

    private void NotifyListOptions() {
        RaisePropertyChanged(nameof(HasGrouping));
        RaisePropertyChanged(nameof(GroupingCount));
        RaisePropertyChanged(nameof(HasFilter));
        RaisePropertyChanged(nameof(HasListOptions));
        RaisePropertyChanged(nameof(ActiveRuleCount));
    }

    private void RestoreSorting(
        IEnumerable<SortDescription> sortDescriptions,
        IReadOnlyDictionary<string, string> oldParameters) {
        var view = Clashes.View;
        using(view.DeferRefresh()) {
            view.SortDescriptions.Clear();
            foreach(var sort in sortDescriptions) {
                if(!oldParameters.TryGetValue(sort.PropertyName, out string key)) {
                    view.SortDescriptions.Add(sort);
                } else if(_propertiesByKey.TryGetValue(key, out var property)) {
                    view.SortDescriptions.Add(new SortDescription(property.PropertyPath, sort.Direction));
                }
            }
        }
    }

    private async Task OpenColumnsDialogAsync() {
        var vm = new ColumnsSelectionViewModel(Properties, VisibleColumnKeys);
        var result = await new ColumnsDialog(vm, _contentDialogService).ShowAsync();
        if(result == ContentDialogResult.Primary) {
            SetVisibleColumns(vm.GetSelectedKeys());
        } else if(result == ContentDialogResult.Secondary) {
            SetVisibleColumns(_defaultColumnKeys);
        } else {
            return;
        }

        _settingsConfig.VisibleClashColumnKeys = _visibleColumnKeys;
        _settingsConfig.SaveProjectConfig();
    }

    private void SetVisibleColumns(IEnumerable<string> keys) {
        var ordered = keys.Where(key => key is not null && _propertiesByKey.ContainsKey(key)).Distinct().ToList();
        string mandatoryColumn = nameof(IClashViewModel.ClashName);
        if(!ordered.Contains(mandatoryColumn)) {
            ordered.Insert(0, mandatoryColumn);
        }
        _visibleColumnKeys = ordered.ToArray();
        RaisePropertyChanged(nameof(VisibleColumnKeys));
        RaisePropertyChanged(nameof(VisibleColumnCount));
        RaisePropertyChanged(nameof(HasCustomColumns));
    }
}

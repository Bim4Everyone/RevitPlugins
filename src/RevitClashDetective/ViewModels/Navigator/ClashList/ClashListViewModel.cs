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
    private const int _chunkSize = 1000;
    private readonly ClashChunk _wholeGroup = new(0, 0);
    private readonly ILocalizationService _localization;
    private readonly IContentDialogService _contentDialogService;
    private readonly ClashPropertiesProvider _propertiesProvider;
    private readonly SettingsConfig _settingsConfig;
    private readonly string[] _defaultColumnKeys = [
        nameof(IClashViewModel.ClashName),
        nameof(IClashViewModel.ClashStatus),
        nameof(IClashViewModel.Comments)
    ];
    private IReadOnlyList<ClashPropertyViewModel> _properties;
    private readonly DelayAction _searchDelay;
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
        ResetProperties(settingsConfig.ParamNames);
        SetVisibleColumns(settingsConfig.VisibleClashColumnKeys ?? _defaultColumnKeys);
        Filter = new ClashFilterViewModel(Properties, _localization);
        Clashes.Filter += (_, e) => e.Accepted = e.Item is IClashViewModel clash
            && MatchesSearch(clash) && Filter.IsMatch(clash);
        _searchDelay = new DelayAction(300, RefreshView);
        OpenFilterDialogCommand = RelayCommand.CreateAsync(OpenFilterDialogAsync);
        ClearFilterCommand = RelayCommand.Create(() => SetFilter(new ClashFilterViewModel(Properties, _localization)));
        OpenGroupingDialogCommand = RelayCommand.CreateAsync(OpenGroupingDialogAsync);
        ClearGroupingCommand = RelayCommand.Create(() => SetGrouping([]));
        SetSource(Array.Empty<IClashViewModel>());
    }

    public ICommand OpenColumnsDialogCommand { get; }
    public ICommand OpenFilterDialogCommand { get; }
    public ICommand ClearFilterCommand { get; }
    public ICommand OpenGroupingDialogCommand { get; }
    public ICommand ClearGroupingCommand { get; }
    public IReadOnlyList<ClashPropertyViewModel> GroupingProperties { get; private set; } = [];
    public int GroupingCount => GroupingProperties.Count;
    public bool HasGrouping => GroupingCount > 0;
    public bool HasListOptions => HasFilter || HasGrouping;
    public CollectionViewSource Clashes { get; } = new();
    public ClashFilterViewModel Filter { get; private set; }
    public bool HasFilter => !Filter.IsEmpty;
    public int ActiveRuleCount => Filter.ActiveRuleCount;
    public IReadOnlyList<string> VisibleColumnKeys => _visibleColumnKeys;
    public int VisibleColumnCount => _visibleColumnKeys.Length;
    public bool HasCustomColumns => !_visibleColumnKeys.SequenceEqual(_defaultColumnKeys);

    public IReadOnlyList<ClashPropertyViewModel> Properties {
        get => _properties;
        private set {
            RaiseAndSetIfChanged(ref _properties, value);
            RaisePropertyChanged(nameof(ElementParamProperties));
        }
    }

    public IReadOnlyList<ClashPropertyViewModel> ElementParamProperties =>
        Properties?.Where(p => p.IsElementParam).ToArray() ?? [];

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
            UpdateGroups(clashes);
            Clashes.Source = clashes;
        }
        UpdateVisibleCount();
    }

    public void RefreshView() {
        CommitEdit();
        if(Clashes.Source is IEnumerable<IClashViewModel> source && !UpdateGroups(source)) {
            Clashes.View?.Refresh();
        }
        UpdateVisibleCount();
    }

    public void RefreshAfterClashChange() {
        if(HasListOptions || !string.IsNullOrWhiteSpace(SearchText) || Clashes.View?.SortDescriptions.Count > 0) {
            _searchDelay.Action();
        }
    }

    private bool UpdateGroups(IEnumerable<IClashViewModel> clashes) {
        bool hasChunks = false;
        foreach(var clash in clashes) {
            clash.Chunk = _wholeGroup;
        }

        if(HasGrouping) {
            IEnumerable<IEnumerable<IClashViewModel>> groups = [
                clashes.Where(clash => MatchesSearch(clash) && Filter.IsMatch(clash))
            ];
            foreach(var property in GroupingProperties) {
                groups = groups.SelectMany(group => group.GroupBy(property.GetText));
            }

            foreach(var group in groups) {
                var rows = group.ToArray();
                if(rows.Length <= _chunkSize) {
                    continue;
                }

                hasChunks = true;
                for(int start = 0; start < rows.Length; start += _chunkSize) {
                    int end = Math.Min(start + _chunkSize, rows.Length);
                    var chunk = new ClashChunk(start + 1, end);
                    for(int index = start; index < end; index++) {
                        rows[index].Chunk = chunk;
                    }
                }
            }
        }

        var paths = GroupingProperties.Select(property => property.PropertyPath).ToList();
        if(hasChunks) {
            paths.Add(nameof(IClashViewModel.Chunk));
        }

        var existingPaths = Clashes.GroupDescriptions.OfType<PropertyGroupDescription>()
            .Select(group => group.PropertyName);
        if(paths.SequenceEqual(existingPaths)) {
            return false;
        }

        using(Clashes.DeferRefresh()) {
            Clashes.GroupDescriptions.Clear();
            foreach(string path in paths) {
                var group = new PropertyGroupDescription(path);
                if(path != nameof(IClashViewModel.Chunk)) {
                    group.SortDescriptions.Add(
                        new SortDescription(nameof(CollectionViewGroup.Name), ListSortDirection.Ascending));
                }
                Clashes.GroupDescriptions.Add(group);
            }
        }

        return true;
    }

    private async Task OpenGroupingDialogAsync() {
        var available = Properties.Where(property => property.CanGroup).ToArray();
        var selected = HasGrouping
            ? GroupingProperties
            : new[] {
                available.First(property => property.Key == nameof(IClashViewModel.FirstDocumentName)),
                available.First(property => property.Key == nameof(IClashViewModel.FirstCategory))
            };
        var draft = new ClashGroupingViewModel(available, selected);
        var result = await new GroupingDialog(draft, _contentDialogService).ShowAsync();
        if(result == ContentDialogResult.Primary) {
            SetGrouping(draft.GetSelected());
        } else if(result == ContentDialogResult.Secondary) {
            SetGrouping([]);
        }
    }

    private void SetGrouping(IReadOnlyList<ClashPropertyViewModel> properties) {
        GroupingProperties = properties;
        RaisePropertyChanged(nameof(GroupingProperties));
        RaisePropertyChanged(nameof(HasGrouping));
        RaisePropertyChanged(nameof(GroupingCount));
        RaisePropertyChanged(nameof(HasListOptions));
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
        var draft = Filter.Copy();
        if(draft.Rules.Count == 0) {
            draft.AddRuleCommand.Execute(null);
        }

        var result = await new FilterDialog(draft, _contentDialogService).ShowAsync();
        if(result == ContentDialogResult.Primary) {
            SetFilter(draft);
        } else if(result == ContentDialogResult.Secondary) {
            ClearFilterCommand.Execute(null);
        }
    }

    private void SetFilter(ClashFilterViewModel filter) {
        Filter = filter;
        RaisePropertyChanged(nameof(Filter));
        RaisePropertyChanged(nameof(HasFilter));
        RaisePropertyChanged(nameof(HasListOptions));
        RaisePropertyChanged(nameof(ActiveRuleCount));
        RefreshView();
    }

    /// <summary>
    /// Пересоздает свойства коллизий по новому списку дополнительных параметров
    /// и убирает настройки списка, которые ссылаются на удаленные параметры
    /// </summary>
    public void ResetProperties(string[] paramNames, Action updateParameterValues = null) {
        var source = Clashes.Source as ICollection<IClashViewModel>;
        var oldParameters = ElementParamProperties
            .ToDictionary(property => property.PropertyPath, property => property.Key);
        var sortDescriptions = Clashes.View?.SortDescriptions.ToArray() ?? [];
        if(updateParameterValues is not null) {
            CommitEdit();
            Clashes.Source = null;
        }

        Properties = _propertiesProvider.GetProperties(paramNames);
        SetVisibleColumns(VisibleColumnKeys);

        if(Filter is not null) {
            GroupingProperties = GroupingProperties
                .Select(property => Properties.FirstOrDefault(other => other.Equals(property)))
                .Where(property => property is not null).ToArray();
            RaisePropertyChanged(nameof(GroupingProperties));
            RaisePropertyChanged(nameof(HasGrouping));
            RaisePropertyChanged(nameof(GroupingCount));
            Filter.RemoveRulesWithout(Properties);
            SetFilter(Filter);
        }

        if(updateParameterValues is null) {
            return;
        }

        updateParameterValues();
        SetSource(source ?? Array.Empty<IClashViewModel>());
        var newParameters = ElementParamProperties
            .ToDictionary(property => property.Key, property => property.PropertyPath);
        using(Clashes.View.DeferRefresh()) {
            Clashes.View.SortDescriptions.Clear();
            foreach(var sort in sortDescriptions) {
                if(!oldParameters.TryGetValue(sort.PropertyName, out string key)) {
                    Clashes.View.SortDescriptions.Add(sort);
                } else if(newParameters.TryGetValue(key, out string path)) {
                    Clashes.View.SortDescriptions.Add(new SortDescription(path, sort.Direction));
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
        var available = Properties.Select(property => property.Key).ToHashSet();
        var ordered = keys.Where(available.Contains).Distinct().ToList();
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

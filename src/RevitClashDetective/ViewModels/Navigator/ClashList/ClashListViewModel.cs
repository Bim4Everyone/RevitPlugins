using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
    private readonly string[] _defaultColumnKeys = [
        nameof(IClashViewModel.ClashName),
        nameof(IClashViewModel.ClashStatus),
        nameof(IClashViewModel.Comments)
    ];
    private IReadOnlyList<ClashPropertyViewModel> _properties;
    private readonly DelayAction _searchDelay;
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
        VisibleColumnKeys = [.. _defaultColumnKeys];
        OpenColumnsDialogCommand = RelayCommand.CreateAsync(OpenColumnsDialogAsync);
        ResetProperties(settingsConfig.ParamNames);
        Filter = new ClashFilterViewModel(Properties, _localization);
        Clashes.Filter += (_, e) => e.Accepted = e.Item is IClashViewModel clash
            && MatchesSearch(clash) && Filter.IsMatch(clash);
        _searchDelay = new DelayAction(300, RefreshView);
        OpenFilterDialogCommand = RelayCommand.CreateAsync(OpenFilterDialogAsync);
        ClearFilterCommand = RelayCommand.Create(() => SetFilter(new ClashFilterViewModel(Properties, _localization)));
        SetSource(Array.Empty<IClashViewModel>());
    }

    public ICommand OpenColumnsDialogCommand { get; }
    public ICommand OpenFilterDialogCommand { get; }
    public ICommand ClearFilterCommand { get; }
    public CollectionViewSource Clashes { get; } = new();
    public ClashFilterViewModel Filter { get; private set; }
    public bool HasFilter => !Filter.IsEmpty;
    public int ActiveRuleCount => Filter.ActiveRuleCount;
    public string FilterSummary => Filter.GetSummary();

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
        Clashes.Source = clashes;
        UpdateVisibleCount();
    }

    public void RefreshView() {
        CommitEdit();
        Clashes.View?.Refresh();
        UpdateVisibleCount();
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
            || clash.Comments.Any(comment => comment.Body?.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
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
        RaisePropertyChanged(nameof(ActiveRuleCount));
        RaisePropertyChanged(nameof(FilterSummary));
        RefreshView();
    }

    /// <summary>
    /// Все свойства коллизий, доступные для столбцов, фильтра и группировки
    /// </summary>
    public IReadOnlyList<ClashPropertyViewModel> Properties {
        get => _properties;
        private set {
            RaiseAndSetIfChanged(ref _properties, value);
            RaisePropertyChanged(nameof(ElementParamProperties));
        }
    }

    public IReadOnlyList<ClashPropertyViewModel> ElementParamProperties =>
        Properties?.Where(p => p.IsElementParam).ToArray() ?? [];

    public ObservableCollection<string> VisibleColumnKeys { get; }

    /// <summary>
    /// Пересоздает свойства коллизий по новому списку дополнительных параметров
    /// и убирает настройки списка, которые ссылаются на удаленные параметры
    /// </summary>
    public void ResetProperties(string[] paramNames) {
        Properties = _propertiesProvider.GetProperties(paramNames);
        var keys = Properties.Select(p => p.Key).ToHashSet();
        foreach(string key in VisibleColumnKeys.Where(k => !keys.Contains(k)).ToArray()) {
            VisibleColumnKeys.Remove(key);
        }

        if(Filter is not null) {
            Filter.RemoveRulesWithout(Properties);
            SetFilter(Filter);
        }
    }

    private async Task OpenColumnsDialogAsync() {
        var vm = new ColumnsSelectionViewModel(Properties, VisibleColumnKeys);
        var result = await new ColumnsDialog(vm, _contentDialogService).ShowAsync();
        if(result == ContentDialogResult.Primary) {
            SetVisibleColumns(vm.GetSelectedKeys());
        } else if(result == ContentDialogResult.Secondary) {
            SetVisibleColumns(_defaultColumnKeys);
        }
    }

    private void SetVisibleColumns(ICollection<string> keys) {
        VisibleColumnKeys.Clear();
        foreach(string key in keys) {
            VisibleColumnKeys.Add(key);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

using Bim4Everyone.RevitFiltration.Controls;

using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitClashDetective.Models;
using RevitClashDetective.Services;

namespace RevitClashDetective.ViewModels.SearchSet;
internal class SearchSetsViewModel : BaseViewModel {
    private readonly RevitRepository _revitRepository;
    private readonly ILocalizationService _localization;
    private readonly SearchSetViewModel _straightSearchSet;
    private readonly SearchSetViewModel _invertedSearchSet;
    private readonly ClashDetectiveSession _session;
    private readonly ISearchSetsRevitService _searchSetsRevitService;
    private readonly IModelessRevitOperations _operations;
    private SearchSetViewModel _searchSet;
    private string _groupProperty = string.Empty;

    public SearchSetsViewModel(RevitRepository revitRepository,
        ILocalizationService localization,
        string name,
        ILogicalFilterContext filterContext,
        IMessageBoxService messageBoxService) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        if(filterContext is null) {
            throw new ArgumentNullException(nameof(filterContext));
        }
        MessageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));

        _straightSearchSet = new SearchSetViewModel(_revitRepository, filterContext, false);
        _invertedSearchSet = new SearchSetViewModel(_revitRepository, filterContext, true);
        SearchSet = _straightSearchSet;
        Name = name;

        InversionChangedCommand = RelayCommand.Create(InversionChanged);
        ShowSetCommand = RelayCommand.Create(ShowSet);
        CloseCommand = RelayCommand.Create(Close);
    }

    public SearchSetsViewModel(
        RevitRepository revitRepository,
        ILocalizationService localization,
        string name,
        ILogicalFilterContext filterContext,
        IMessageBoxService messageBoxService,
        IEnumerable<SearchSetRow> straightRows,
        IEnumerable<SearchSetRow> invertedRows,
        IModelessRevitOperations operations,
        ClashDetectiveSession session,
        ISearchSetsRevitService searchSetsRevitService) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        if(filterContext is null) {
            throw new ArgumentNullException(nameof(filterContext));
        }
        MessageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _searchSetsRevitService = searchSetsRevitService
                                  ?? throw new ArgumentNullException(nameof(searchSetsRevitService));
        _straightSearchSet = new SearchSetViewModel(
            _revitRepository, filterContext, false, straightRows, operations, _searchSetsRevitService);
        _invertedSearchSet = new SearchSetViewModel(
            _revitRepository, filterContext, true, invertedRows, operations, _searchSetsRevitService);
        SearchSet = _straightSearchSet;
        Name = name;

        InversionChangedCommand = RelayCommand.CreateAsync(InversionChangedAsync);
        ShowSetCommand = RelayCommand.CreateAsync(ShowSetAsync);
        BackCommand = RelayCommand.Create(Back);
    }

    public IMessageBoxService MessageBoxService { get; }

    public string Name { get; }

    public bool Inverted { get; set; }

    public string GroupProperty {
        get => _groupProperty;
        set {
            RaiseAndSetIfChanged(ref _groupProperty, value);
            SearchSet.Grid.GroupBy(value);
        }
    }

    public ICommand InversionChangedCommand { get; }
    public ICommand CloseCommand { get; }
    public ICommand BackCommand { get; }
    public ICommand ShowSetCommand { get; }

    public SearchSetViewModel SearchSet {
        get => _searchSet;
        set => RaiseAndSetIfChanged(ref _searchSet, value);
    }

    public static SearchSetPreviewData PrepareData(
        RevitRepository revitRepository,
        ILogicalFilterContext filterContext) {
        return new SearchSetPreviewData(
            SearchSetViewModel.PrepareRows(revitRepository, filterContext, false),
            SearchSetViewModel.PrepareRows(revitRepository, filterContext, true));
    }

    private void InversionChanged() {
        SwitchSearchSet();
        ShowSet();
    }

    private async Task InversionChangedAsync() {
        SwitchSearchSet();
        await ShowSetAsync();
    }

    private void SwitchSearchSet() {
        var searchSet = Inverted ? _invertedSearchSet : _straightSearchSet;
        searchSet.Grid.GroupBy(GroupProperty);
        SearchSet = searchSet;
    }

    private void Close() {
        _revitRepository.DoAction(ExecuteCreateFiltersCommand);
    }

    private void Back() {
        _session.RequestSearchSets();
    }

    private void ExecuteCreateFiltersCommand() {
        var command = new CreateFiltersCommand();
        command.ExecuteCommand(_revitRepository.UiApplication, Name);
    }

    /// <summary>
    /// Показывает текущий набор на виде коллизий, скрывая элементы противоположного набора.
    /// </summary>
    private void ShowSet() {
        var setToHide = Inverted ? _straightSearchSet : _invertedSearchSet;
        try {
            _revitRepository.ShowElements(setToHide.GetRevitFilter(), SearchSet.GetCategories());
        } catch(InvalidOperationException ex) {
            ShowError(ex);
        }
    }

    private async Task ShowSetAsync() {
        var setToHide = Inverted ? _straightSearchSet : _invertedSearchSet;
        var visibleSet = SearchSet;
        try {
            while(true) {
                try {
                    await _operations.RunAsync(() => {
                        _searchSetsRevitService.ShowElements(setToHide, visibleSet);
                        return true;
                    }, CancellationToken.None);
                    break;
                } catch(InvalidOperationException) when(_operations.IsBusy) {
                    await Task.Delay(50);
                }
            }
        } catch(OperationCanceledException) {
        } catch(InvalidOperationException ex) {
            ShowError(ex);
        }
    }

    private void ShowError(InvalidOperationException exception) {
        MessageBoxService.Show(
            exception.Message,
            _localization.GetLocalizedString("BIM"),
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Error,
            System.Windows.MessageBoxResult.OK);
    }
}

internal sealed class SearchSetPreviewData {
    public SearchSetPreviewData(
        IReadOnlyCollection<SearchSetRow> straightRows,
        IReadOnlyCollection<SearchSetRow> invertedRows) {
        StraightRows = straightRows ?? throw new ArgumentNullException(nameof(straightRows));
        InvertedRows = invertedRows ?? throw new ArgumentNullException(nameof(invertedRows));
    }

    public IReadOnlyCollection<SearchSetRow> StraightRows { get; }
    public IReadOnlyCollection<SearchSetRow> InvertedRows { get; }
}

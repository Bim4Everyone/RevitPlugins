using System;
using System.Windows.Input;

using Bim4Everyone.RevitFiltration.Controls;

using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitClashDetective.Models;
using RevitClashDetective.Services;

namespace RevitClashDetective.ViewModels.SearchSet;
internal class SearchSetPreviewPageViewModel : BaseViewModel {
    private readonly RevitRepository _revitRepository;
    private readonly ILocalizationService _localization;
    private readonly SearchSetViewModel _straightSearchSet;
    private readonly SearchSetViewModel _invertedSearchSet;
    private readonly ClashDetectiveSession _session;
    private SearchSetViewModel _searchSet;

    public SearchSetPreviewPageViewModel(
        RevitRepository revitRepository,
        ILocalizationService localization,
        string name,
        ILogicalFilterContext filterContext,
        IMessageBoxService messageBoxService,
        ClashDetectiveSession session) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        if(filterContext is null) {
            throw new ArgumentNullException(nameof(filterContext));
        }
        MessageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _straightSearchSet = new SearchSetViewModel(
            _revitRepository, filterContext, false);
        _invertedSearchSet = new SearchSetViewModel(
            _revitRepository, filterContext, true);
        SearchSet = _straightSearchSet;
        Name = name;

        InversionChangedCommand = RelayCommand.Create(InversionChanged);
        ShowSetCommand = RelayCommand.Create(ShowSet);
        BackCommand = RelayCommand.Create(Back);
    }

    public IMessageBoxService MessageBoxService { get; }

    public string Name { get; }

    public bool Inverted { get; set; }

    public ICommand InversionChangedCommand { get; }
    public ICommand BackCommand { get; }
    public ICommand ShowSetCommand { get; }

    public SearchSetViewModel SearchSet {
        get => _searchSet;
        set => RaiseAndSetIfChanged(ref _searchSet, value);
    }

    private void InversionChanged() {
        var searchSet = Inverted ? _invertedSearchSet : _straightSearchSet;
        SearchSet = searchSet;
        ShowSet();
    }

    private void Back() {
        _session.RequestSearchSets();
    }

    private void ShowSet() {
        var setToHide = Inverted ? _straightSearchSet : _invertedSearchSet;
        try {
            _revitRepository.ShowElements(setToHide.GetRevitFilter(), SearchSet.GetCategories());
        } catch(InvalidOperationException exception) {
            ShowError(exception);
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

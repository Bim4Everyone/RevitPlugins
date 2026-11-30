using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

using Bim4Everyone.RevitFiltration;
using Bim4Everyone.RevitFiltration.Controls;

using dosymep.Bim4Everyone;
using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using Ninject;
using Ninject.Syntax;

using RevitClashDetective.Models;
using RevitClashDetective.Models.FilterModel;
using RevitClashDetective.Models.Filtration;
using RevitClashDetective.Resources;
using RevitClashDetective.Services;
using RevitClashDetective.ViewModels.Common;
using RevitClashDetective.ViewModels.SearchSet;
using RevitClashDetective.ViewModels.Services;
using RevitClashDetective.Views.Common;

using Wpf.Ui;

using ContentDialogResult = Wpf.Ui.Controls.ContentDialogResult;

namespace RevitClashDetective.ViewModels.FilterCreatorViewModels;

internal class FiltersViewModel : BaseViewModel, IWindowClosingHandler {
    private readonly RevitRepository _revitRepository;
    private readonly ILocalizationService _localization;
    private readonly IResolutionRoot _resolutionRoot;
    private readonly ILogicalFilterProviderFactory _filterProviderFactory;
    private readonly IFilterContextParser _filterContextParser;
    private readonly ILogicalFilterFactory _filterFactory;
    private readonly IContentDialogService _contentDialogService;
    private readonly IModelessRevitOperations _operations;
    private readonly ClashDetectiveSession _session;
    private readonly ISearchSetsRevitService _searchSetsRevitService;
    private FiltersConfig _config;
    private DataProvider _dataProvider;
    private LegacyFilterConverter _legacyFilterConverter;
    private ObservableCollection<FilterViewModel> _filters;
    private string _errorText;
    private string _messageText;
    private DispatcherTimer _timer;
    private FilterViewModel _selectedFilter;
    private bool _hasUnsavedChanges;
    private bool _canCancel = true;
    private bool _initialized;
    private int _operationPending;

    public FiltersViewModel(
        RevitRepository revitRepository,
        ILocalizationService localization,
        ILanguageService languageService,
        IOpenFileDialogService openFileDialogService,
        ISaveFileDialogService saveFileDialogService,
        IMessageBoxService messageBoxService,
        IResolutionRoot resolutionRoot,
        FiltersConfig config,
        ILogicalFilterProviderFactory filterProviderFactory,
        IFilterContextParser filterContextParser,
        DataProvider dataProvider,
        LegacyFilterConverter legacyFilterConverter,
        ILogicalFilterFactory filterFactory,
        IContentDialogService contentDialogService = null,
        IModelessRevitOperations operations = null,
        ClashDetectiveSession session = null,
        ISearchSetsRevitService searchSetsRevitService = null) {

        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        LanguageService = languageService ?? throw new ArgumentNullException(nameof(languageService));
        OpenFileDialogService = openFileDialogService ?? throw new ArgumentNullException(nameof(openFileDialogService));
        SaveFileDialogService = saveFileDialogService ?? throw new ArgumentNullException(nameof(saveFileDialogService));
        MessageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
        _resolutionRoot = resolutionRoot ?? throw new ArgumentNullException(nameof(resolutionRoot));
        _filterProviderFactory = filterProviderFactory
                                 ?? throw new ArgumentNullException(nameof(filterProviderFactory));
        _filterContextParser = filterContextParser ?? throw new ArgumentNullException(nameof(filterContextParser));
        _filterFactory = filterFactory ?? throw new ArgumentNullException(nameof(filterFactory));
        _contentDialogService = contentDialogService;
        _operations = operations;
        _session = session;
        _searchSetsRevitService = searchSetsRevitService;
        _config = config;
        _dataProvider = dataProvider;
        _legacyFilterConverter = legacyFilterConverter;

        if(_operations is null) {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _dataProvider = dataProvider ?? throw new ArgumentNullException(nameof(dataProvider));
            _legacyFilterConverter = legacyFilterConverter
                                     ?? throw new ArgumentNullException(nameof(legacyFilterConverter));
            InitializeFilters();
            _initialized = true;
        } else {
            _searchSetsRevitService = searchSetsRevitService
                                      ?? throw new ArgumentNullException(nameof(searchSetsRevitService));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _contentDialogService = contentDialogService
                                    ?? throw new ArgumentNullException(nameof(contentDialogService));
            SetFilters([]);
            CanCancel = false;
        }
        InitializeTimer();

        CreateCommand = RelayCommand.CreateAsync(Create);
        DeleteCommand = RelayCommand.Create<IList>(Delete, CanDelete);
        RenameCommand = RelayCommand.CreateAsync(Rename, CanRename);
        CopyCommand = RelayCommand.CreateAsync(Copy, CanCopy);
        SaveCommand = RelayCommand.CreateAsync(Save, CanSave);
        SaveAsCommand = RelayCommand.CreateAsync(SaveAs, CanSave);
        LoadCommand = RelayCommand.CreateAsync(Load);
        CheckSearchSetCommand = RelayCommand.CreateAsync(CheckSearchSet, CanCheckSearchSet);
        InitializeCommand = RelayCommand.CreateAsync(InitializeAsync, CanInitialize);

        if(_initialized) {
            SelectedFilter = Filters.FirstOrDefault();
        }
    }

    public string ErrorText {
        get => _errorText;
        set => RaiseAndSetIfChanged(ref _errorText, value);
    }

    public string MessageText {
        get => _messageText;
        set => RaiseAndSetIfChanged(ref _messageText, value);
    }

    public bool CanCancel {
        get => _canCancel;
        private set => RaiseAndSetIfChanged(ref _canCancel, value);
    }

    public bool HasUnsavedChanges {
        get => _hasUnsavedChanges;
        private set => RaiseAndSetIfChanged(ref _hasUnsavedChanges, value);
    }

    public ICommand InitializeCommand { get; }
    public ICommand CreateCommand { get; }
    public ICommand CopyCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand RenameCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand SaveAsCommand { get; }
    public ICommand LoadCommand { get; }
    public ICommand CheckSearchSetCommand { get; }
    public IOpenFileDialogService OpenFileDialogService { get; }
    public ISaveFileDialogService SaveFileDialogService { get; }
    public IMessageBoxService MessageBoxService { get; }

    /// <summary>
    /// Сервис для установки локализации в контроле фильтрации
    /// </summary>
    public ILanguageService LanguageService { get; }

    public FilterViewModel SelectedFilter {
        get => _selectedFilter;
        set => RaiseAndSetIfChanged(ref _selectedFilter, value);
    }

    public ObservableCollection<FilterViewModel> Filters {
        get => _filters;
        private set => RaiseAndSetIfChanged(ref _filters, value);
    }

    public IEnumerable<FilterSettings> GetFilters() {
        return Filters.Select(item => new FilterSettings() {
            Name = item.Name,
            FilterContext = _filterContextParser.Serialize(item.FilterProvider.GetFilter())
        });
    }

    private bool CanInitialize() {
        return _operations is not null && !_initialized && _operationPending == 0;
    }

    private bool CanEdit() {
        return _initialized && _operationPending == 0;
    }

    private async Task InitializeAsync() {
        if(!TryBeginOperation()) {
            return;
        }
        try {
            var initialization = await _operations.RunAsync(
                () => _searchSetsRevitService.GetInitializationData(), CancellationToken.None);
            _config = initialization.Config;
            _dataProvider = initialization.DataProvider;
            _legacyFilterConverter = new LegacyFilterConverter(
                _filterFactory, _filterProviderFactory, _dataProvider);
            InitializeFilters();
            SelectedFilter = Filters.FirstOrDefault();
            HasUnsavedChanges = false;
            _initialized = true;
        } catch(OperationCanceledException) {
        } catch(Exception ex) {
            ErrorText = ex.Message;
        } finally {
            EndOperation();
        }
    }

    private void InitializeFilters() {
        SetFilters(InitializeFilters(_config));
    }

    private IEnumerable<FilterViewModel> InitializeFilters(FiltersConfig config) {
        var filters = (config.FilterSettings.Count > 0
                ? CreateFilters(config.FilterSettings)
                : CreateFilters(config.Filters))
            .OrderBy(item => item.Name)
            .ToArray();

        string[] notLoadedFilters = [
            .. filters
                .Where(item => !item.FilterProvider.CanGetFilter(out _))
                .Select(item => item.Name)
        ];

        if(notLoadedFilters.Length > 0) {
            MessageBoxService.Show(
                _localization.GetLocalizedString(
                    "FilterCreation.Validation.NotLoadedFilters",
                    string.Join("\n", notLoadedFilters)),
                _localization.GetLocalizedString("BIM"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        return filters;
    }

    private IEnumerable<FilterViewModel> CreateFilters(ICollection<FilterSettings> filterSettings) {
        foreach(var settings in filterSettings) {
            var provider = _filterContextParser.TryParse(settings.FilterContext, out var context)
                ? _filterProviderFactory.Create(_dataProvider, context!)
                : _filterProviderFactory.Create(_dataProvider);
            yield return new FilterViewModel(settings.Name, provider, _filterContextParser);
        }
    }

    private IEnumerable<FilterViewModel> CreateFilters(ICollection<Filter> legacyFilters) {
        foreach(var legacyFilter in legacyFilters) {
            yield return new FilterViewModel(
                legacyFilter.Name,
                _legacyFilterConverter.Convert(legacyFilter),
                _filterContextParser);
        }
    }

    private void SetFilters(IEnumerable<FilterViewModel> filters) {
        if(Filters is not null) {
            foreach(var filter in Filters) {
                filter.PropertyChanged -= OnFilterChanged;
            }
        }
        Filters = new ObservableCollection<FilterViewModel>(filters.OrderBy(item => item.Name));
        foreach(var filter in Filters) {
            filter.PropertyChanged += OnFilterChanged;
        }
    }

    private void OnFilterChanged(object sender, PropertyChangedEventArgs e) {
        if(sender is FilterViewModel filter && filter.Modified) {
            HasUnsavedChanges = true;
        }
    }

    private async Task Create() {
        if(!CanEdit()) {
            return;
        }
        string name = await GetFilterName(_localization.GetLocalizedString("FilterCreation.AddSearchSet"));
        if(name is null || !CanEdit()) {
            return;
        }

        var newFilter = new FilterViewModel(
            name, _filterProviderFactory.Create(_dataProvider), _filterContextParser);
        SetFilters(Filters.Concat([newFilter]));
        SelectedFilter = newFilter;
        HasUnsavedChanges = true;
    }

    private async Task<string> GetFilterName(string title, string currentName = null) {
        var nameViewModel = new EntityNameViewModel(
            _localization, Filters.Select(f => f.Name), currentName, title);
        if(_operations is null) {
            var view = _resolutionRoot.Get<EntityNameView>();
            view.DataContext = nameViewModel;
            return view.ShowDialog() == true ? nameViewModel.Name : null;
        }

        var dialog = new EntityNameDialog(nameViewModel, _contentDialogService);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? nameViewModel.Name : null;
    }

    private void Delete(IList selectedItems) {
        if(!CanEdit()) {
            return;
        }
        var filters = selectedItems?.OfType<FilterViewModel>().ToArray() ?? [];
        if(filters.Length == 0) {
            return;
        }
        if(MessageBoxService.Show(
               _localization.GetLocalizedString(
                   "FilterCreation.DeleteFilterPrompt",
                   string.Join(", ", filters.Select(item => item.Name))),
            _localization.GetLocalizedString("BIM"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No) == MessageBoxResult.Yes) {
            SetFilters(Filters.Except(filters));
            SelectedFilter = Filters.FirstOrDefault();
            HasUnsavedChanges = true;
        }
    }

    private bool CanDelete(IList selectedItems) {
        return CanEdit()
               && selectedItems != null
               && selectedItems.OfType<FilterViewModel>().Any();
    }

    private async Task Rename() {
        if(!CanEdit()) {
            return;
        }
        FilterViewModel selectedFilter = SelectedFilter;
        string name = await GetFilterName(
            _localization.GetLocalizedString("FilterCreation.RenameSearchSet"), selectedFilter.Name);
        if(name is null || !CanEdit()) {
            return;
        }

        selectedFilter.Name = name;
        SetFilters(Filters);
        SelectedFilter = selectedFilter;
        HasUnsavedChanges = true;
    }

    private bool CanRename() {
        return CanEdit() && SelectedFilter is not null;
    }

    private async Task Copy() {
        if(!CanEdit()) {
            return;
        }
        FilterViewModel selectedFilter = SelectedFilter;
        string name = await GetFilterName(
            _localization.GetLocalizedString("FilterCreation.CopySearchSet"), selectedFilter.Name);
        if(name is null || !CanEdit()) {
            return;
        }

        var newFilter = new FilterViewModel(
            name, CopyFilterProvider(selectedFilter), _filterContextParser);
        SetFilters(Filters.Concat([newFilter]));
        SelectedFilter = newFilter;
        HasUnsavedChanges = true;
    }

    private bool CanCopy() {
        return CanEdit()
               && SelectedFilter is not null
               && SelectedFilter.FilterProvider.CanGetFilter(out _);
    }

    private ILogicalFilterProvider CopyFilterProvider(FilterViewModel filter) {
        string filterContext = _filterContextParser.Serialize(filter.FilterProvider.GetFilter());
        return _filterContextParser.TryParse(filterContext, out var context)
            ? _filterProviderFactory.Create(_dataProvider, context!)
            : _filterProviderFactory.Create(_dataProvider);
    }

    private async Task Save() {
        await SaveProject(null);
    }

    private async Task SaveAs() {
        if(!CanSave() || !TryBeginOperation()) {
            return;
        }
        try {
            if(_operations is null) {
                var filtersConfig = GetFiltersConfig();
                new ConfigSaverService(_revitRepository, SaveFileDialogService).Save(filtersConfig);
            } else {
                SaveFileDialogService.AddExtension = true;
                SaveFileDialogService.Filter = "ClashConfig |*.json";
                SaveFileDialogService.FilterIndex = 1;
                if(!SaveFileDialogService.ShowDialog(_searchSetsRevitService.FileDialogPath, "config")) {
                    return;
                }
                FilterSettings[] settings = GetFilters().ToArray();
                string fileName = SaveFileDialogService.File.FullName;
                await _operations.RunAsync(() => {
                    _searchSetsRevitService.Export(settings, fileName);
                    return true;
                }, CancellationToken.None);
            }
            MessageText = _localization.GetLocalizedString("FilterCreation.SuccessSave");
            RefreshMessage();
        } catch(OperationCanceledException) {
        } catch(Exception ex) {
            ErrorText = ex.Message;
        } finally {
            EndOperation();
        }
    }

    private async Task SaveProject(FilterViewModel previewFilter) {
        if(!CanSave() || !TryBeginOperation()) {
            return;
        }
        bool projectSaved = false;
        try {
            FilterSettings[] settings = GetFilters().ToArray();
            SearchSetPreviewData previewData = null;
            if(_operations is null) {
                GetFiltersConfig(settings).SaveProjectConfig();
                projectSaved = true;
            } else {
                ILogicalFilterContext filterContext = previewFilter?.FilterProvider.GetFilter();
                previewData = await _operations.RunAsync(() => {
                    _searchSetsRevitService.SaveProject(settings);
                    projectSaved = true;
                    return previewFilter is null
                        ? null
                        : SearchSetsViewModel.PrepareData(_revitRepository, filterContext);
                }, CancellationToken.None);
            }

            OnProjectSaved();
            if(previewFilter is not null) {
                if(_operations is null) {
                    var vm = new SearchSetsViewModel(
                        _revitRepository,
                        _localization,
                        previewFilter.Name,
                        previewFilter.FilterProvider.GetFilter(),
                        MessageBoxService);
                    var view = _resolutionRoot.Get<RevitClashDetective.Views.Filters.SearchSetView>();
                    view.DataContext = vm;
                    view.Show();
                } else {
                    var preview = new SearchSetsViewModel(
                        _revitRepository,
                        _localization,
                        previewFilter.Name,
                        previewFilter.FilterProvider.GetFilter(),
                        MessageBoxService,
                        previewData.StraightRows,
                        previewData.InvertedRows,
                        _operations,
                        _session,
                        _searchSetsRevitService);
                    _session.RequestSearchSetPreview(preview);
                }
            }
        } catch(OperationCanceledException) {
            if(projectSaved) {
                OnProjectSaved();
            }
        } catch(Exception ex) {
            if(projectSaved) {
                OnProjectSaved();
            }
            ErrorText = ex.Message;
        } finally {
            EndOperation();
        }
    }

    private void OnProjectSaved() {
        foreach(var filter in Filters) {
            filter.AcceptChanges();
        }
        HasUnsavedChanges = false;
        MessageText = _localization.GetLocalizedString("FilterCreation.SuccessSave");
        RefreshMessage();
        _session?.NotifyFiltersSaved();
    }

    private FiltersConfig GetFiltersConfig(ICollection<FilterSettings> settings = null) {
        string revitFilePath = Path.Combine(_revitRepository.GetObjectName(), _revitRepository.GetDocumentName());
        var filtersConfig = FiltersConfig.GetFiltersConfig(revitFilePath, _revitRepository.Doc);
        filtersConfig.FilterSettings = (settings ?? GetFilters().ToArray()).ToList();
        filtersConfig.Filters = LegacyConfigPoison.Create(_revitRepository);
        filtersConfig.RevitVersion = ModuleEnvironment.RevitVersion;
        return filtersConfig;
    }

    private bool CanSave() {
        if(!CanEdit()) {
            return false;
        }
        foreach(var filter in Filters) {
            if(!filter.FilterProvider.CanGetFilter(out var errors)) {
                ErrorText = $"{filter.Name}: {errors?.FirstOrDefault()?.Message}";
                return false;
            }
        }
        ErrorText = null;
        return true;
    }

    private async Task Load() {
        if(!CanEdit() || !TryBeginOperation()) {
            return;
        }
        try {
            FiltersConfig config;
            if(_operations is null) {
                var configLoader = new ConfigLoaderService(
                    _revitRepository, _localization, OpenFileDialogService, MessageBoxService);
                config = configLoader.Load<FiltersConfig>();
                configLoader.CheckConfig(config);
            } else {
                OpenFileDialogService.Filter = "ClashConfig |*.json";
                if(!OpenFileDialogService.ShowDialog(_searchSetsRevitService.FileDialogPath)) {
                    return;
                }
                string fileName = OpenFileDialogService.File.FullName;
                config = await _operations.RunAsync(
                    () => _searchSetsRevitService.Load(fileName), CancellationToken.None);
                new ConfigLoaderService(
                    _revitRepository, _localization, OpenFileDialogService, MessageBoxService)
                    .CheckConfig(config);
            }

            var newFilters = InitializeFilters(config).ToList();
            var nameResolver = new NameResolver<FilterViewModel>(Filters, newFilters);
            SetFilters(nameResolver.GetCollection());
            SelectedFilter = Filters.FirstOrDefault();
            HasUnsavedChanges = true;
            MessageText = _localization.GetLocalizedString("FilterCreation.SuccessLoad");
            RefreshMessage();
        } catch(pyRevitLabs.Json.JsonSerializationException) {
            MessageBoxService.Show(
                _localization.GetLocalizedString("ConfigLoader.InvalidFile"),
                _localization.GetLocalizedString("BIM"),
                MessageBoxButton.OK,
                MessageBoxImage.Error,
                MessageBoxResult.OK);
        } catch(OperationCanceledException) {
        } catch(Exception ex) {
            ErrorText = ex.Message;
        } finally {
            EndOperation();
        }
    }

    private async Task CheckSearchSet() {
        await SaveProject(SelectedFilter);
    }

    private bool CanCheckSearchSet() {
        return SelectedFilter is not null && CanSave();
    }

    private void InitializeTimer() {
        _timer = new DispatcherTimer {
            Interval = new TimeSpan(0, 0, 0, 3)
        };
        _timer.Tick += (s, a) => { MessageText = null; _timer.Stop(); };
    }

    private void RefreshMessage() {
        _timer.Start();
    }

    private bool TryBeginOperation() {
        if(Interlocked.CompareExchange(ref _operationPending, 1, 0) != 0) {
            return false;
        }
        CanCancel = false;
        return true;
    }

    private void EndOperation() {
        Interlocked.Exchange(ref _operationPending, 0);
        CanCancel = _initialized;
    }

    public void OnWindowClosing(CancelEventArgs e) {
        if(SaveCommand.CanExecute(default)
           && MessageBoxService.Show(
               _localization.GetLocalizedString("FilterCreation.SavePrompt"),
               _localization.GetLocalizedString("BIM"),
               MessageBoxButton.YesNo,
               MessageBoxImage.Question)
           == MessageBoxResult.Yes) {
            SaveCommand.Execute(default);
        } else if(!SaveCommand.CanExecute(default)
                  && MessageBoxService.Show(
                      _localization.GetLocalizedString("FilterCreation.CannotSavePrompt"),
                      _localization.GetLocalizedString("BIM"),
                      MessageBoxButton.OKCancel,
                      MessageBoxImage.Warning)
                  == MessageBoxResult.Cancel) {
            e.Cancel = true;
        }
    }
}

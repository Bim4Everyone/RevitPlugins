using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

using dosymep.Bim4Everyone;
using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using Ninject;
using Ninject.Syntax;

using RevitClashDetective.Models;
using RevitClashDetective.Models.Filtration;
using RevitClashDetective.Services;
using RevitClashDetective.ViewModels.Common;
using RevitClashDetective.ViewModels.Services;
using RevitClashDetective.Views.Common;

using Wpf.Ui;

using ContentDialogResult = Wpf.Ui.Controls.ContentDialogResult;

namespace RevitClashDetective.ViewModels.ClashDetective;
internal class MainViewModel : BaseViewModel {
    private string _errorText;

    private ChecksConfig _checksConfig;
    private readonly FilterContextsProvider _filterContextsProvider;
    private readonly RevitRepository _revitRepository;
    private readonly ILocalizationService _localization;
    private readonly IContentDialogService _contentDialogService;
    private readonly IResolutionRoot _resolutionRoot;
    private readonly SettingsConfig _settingsConfig;
    private readonly IModelessRevitOperations _operations;
    private readonly ClashDetectiveSession _session;
    private readonly IChecksRevitService _checksRevitService;
    private bool _canCancel = true;
    private string _messageText;
    private ObservableCollection<CheckViewModel> _allChecks;
    private CheckViewModel _selectedCheck;
    private CollectionViewSource _checks;
    private string _checksFilter;
    private bool _hasUnsavedChanges;
    private bool _initialized;
    private int _operationPending;
    private ChecksInitializationData _initializationData;
    private bool _filtersRefreshPending;

    public MainViewModel(
        RevitRepository revitRepository,
        ILocalizationService localizationService,
        IOpenFileDialogService openFileDialogService,
        ISaveFileDialogService saveFileDialogService,
        IMessageBoxService messageBoxService,
        IContentDialogService contentDialogService,
        IResolutionRoot resolutionRoot,
        SettingsConfig settingsConfig,
        ChecksConfig checksConfig,
        FilterContextsProvider filterContextsProvider,
        IModelessRevitOperations operations = null,
        ClashDetectiveSession session = null,
        IChecksRevitService checksRevitService = null) {

        _filterContextsProvider = filterContextsProvider
            ?? throw new ArgumentNullException(nameof(filterContextsProvider));
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        _localization = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        OpenFileDialogService = openFileDialogService ?? throw new ArgumentNullException(nameof(openFileDialogService));
        SaveFileDialogService = saveFileDialogService ?? throw new ArgumentNullException(nameof(saveFileDialogService));
        MessageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
        _contentDialogService = contentDialogService ?? throw new ArgumentNullException(nameof(contentDialogService));
        _resolutionRoot = resolutionRoot ?? throw new ArgumentNullException(nameof(resolutionRoot));
        _settingsConfig = settingsConfig ?? throw new ArgumentNullException(nameof(settingsConfig));
        _checksConfig = checksConfig;
        _operations = operations;
        _session = session;
        _checksRevitService = checksRevitService;
        if(_operations is not null && _checksRevitService is null) {
            throw new ArgumentNullException(nameof(checksRevitService));
        }
        if(_operations is ModelessRevitOperations modelessOperations) {
            _session?.OwnOperations(modelessOperations);
        }

        if(_operations is null) {
            if(checksConfig is null) {
                throw new ArgumentNullException(nameof(checksConfig));
            }
            if(_checksConfig.Checks.Count > 0) {
                InitializeChecks();
            } else {
                InitializeEmptyCheck();
            }
            _initialized = true;
        } else {
            SetAllChecks([]);
            CanCancel = false;
        }

        AddCheckCommand = RelayCommand.CreateAsync(AddCheck);
        RenameCheckCommand = RelayCommand.CreateAsync(RenameCheck, CanRenameCheck);
        CopyCheckCommand = RelayCommand.CreateAsync(CopyCheck, CanCopyCheck);
        RemoveCheckCommand = RelayCommand.Create<IList>(RemoveCheck, CanRemove);
        FindClashesCommand = RelayCommand.CreateAsync(FindClashes, CanFindClashes);
        InitializeCommand = RelayCommand.CreateAsync(InitializeAsync, CanInitialize);

        SaveClashesCommand = RelayCommand.Create(SaveConfig);
        SaveAsClashesCommand = RelayCommand.CreateAsync(SaveAsConfig);
        LoadClashCommand = RelayCommand.CreateAsync(LoadConfig);
        AskForSaveCommand = RelayCommand.Create(AskForSave);

        PropertyChanged += ChecksFilterPropertyChanged;
        if(_session is not null) {
            _session.FiltersSaved += OnFiltersSaved;
        }
    }

    public bool CanCancel {
        get => _canCancel;
        set => RaiseAndSetIfChanged(ref _canCancel, value);
    }

    public bool HasUnsavedChanges {
        get => _hasUnsavedChanges;
        private set => RaiseAndSetIfChanged(ref _hasUnsavedChanges, value);
    }

    public string ErrorText {
        get => _errorText;
        set => RaiseAndSetIfChanged(ref _errorText, value);
    }

    public string ChecksFilter {
        get => _checksFilter;
        set => RaiseAndSetIfChanged(ref _checksFilter, value);
    }

    public string MessageText {
        get => _messageText;
        set => RaiseAndSetIfChanged(ref _messageText, value);
    }

    public CheckViewModel SelectedCheck {
        get => _selectedCheck;
        set => RaiseAndSetIfChanged(ref _selectedCheck, value);
    }

    public ICommand AskForSaveCommand { get; }
    public ICommand InitializeCommand { get; }
    public ICommand AddCheckCommand { get; }
    public ICommand RenameCheckCommand { get; }
    public ICommand CopyCheckCommand { get; }
    public ICommand RemoveCheckCommand { get; }
    public ICommand FindClashesCommand { get; }
    public ICommand SaveAsClashesCommand { get; }
    public ICommand SaveClashesCommand { get; }
    public ICommand LoadClashCommand { get; }
    public IOpenFileDialogService OpenFileDialogService { get; }
    public ISaveFileDialogService SaveFileDialogService { get; }
    public IMessageBoxService MessageBoxService { get; }

    public CollectionViewSource Checks {
        get => _checks;
        private set => RaiseAndSetIfChanged(ref _checks, value);
    }

    private ObservableCollection<CheckViewModel> AllChecks {
        get => _allChecks;
        set => RaiseAndSetIfChanged(ref _allChecks, value);
    }

    private bool CanInitialize() {
        return _operations is not null && !_initialized && _operationPending == 0;
    }

    private bool CanEditChecks() {
        return _initialized && _operationPending == 0;
    }

    private async Task InitializeAsync() {
        if(!TryBeginOperation()) {
            return;
        }

        try {
            var initialization = await _operations.RunAsync(() => {
                ChecksConfig config = _checksRevitService.GetChecksConfig();
                return new {
                    Config = config,
                    Data = _checksRevitService.GetInitializationData(config)
                };
            }, CancellationToken.None);
            _checksConfig = initialization.Config;
            _initializationData = initialization.Data;
            if(_checksConfig.Checks.Count > 0) {
                InitializeChecks();
            } else {
                InitializeEmptyCheck();
            }
            HasUnsavedChanges = false;
            _initialized = true;
        } catch(OperationCanceledException) {
        } catch(Exception ex) {
            ErrorText = ex.Message;
        } finally {
            EndOperation();
        }
    }

    private void InitializeChecks() {
        SetAllChecks(InitializeChecks(_checksConfig).OrderBy(c => c.Name));
    }

    private IEnumerable<CheckViewModel> InitializeChecks(ChecksConfig config) {
        foreach(var check in config.Checks) {
            yield return CreateCheck(check);
        }
    }

    private CheckViewModel CreateCheck(Check check = null) {
        return new CheckViewModel(_revitRepository,
            _localization,
            OpenFileDialogService,
            SaveFileDialogService,
            MessageBoxService,
            _settingsConfig,
            _filterContextsProvider,
            _contentDialogService,
            check,
            _session,
            _initializationData);
    }

    private void ChecksFilterPropertyChanged(object sender, PropertyChangedEventArgs e) {
        if(e.PropertyName == nameof(ChecksFilter)) {
            Checks?.View.Refresh();
        }
    }

    private void InitializeEmptyCheck() {
        SetAllChecks([CreateCheck()]);
    }

    private void SetAllChecks(IEnumerable<CheckViewModel> checks) {
        if(AllChecks is not null) {
            foreach(var check in AllChecks) {
                check.PersistedSettingsChanged -= OnCheckPersistedSettingsChanged;
            }
        }

        AllChecks = [..checks];
        foreach(var check in AllChecks) {
            check.PersistedSettingsChanged += OnCheckPersistedSettingsChanged;
        }
        SetChecks(AllChecks);
    }

    private void SetChecks(ICollection<CheckViewModel> sourceChecks) {
        Checks = new CollectionViewSource { Source = sourceChecks };
        Checks.Filter += ChecksFilterHandler;
        Checks.SortDescriptions.Add(new SortDescription(
            nameof(CheckViewModel.Name),
            ListSortDirection.Ascending));
        Checks.IsLiveSortingRequested = true;
    }

    private void ChecksFilterHandler(object sender, FilterEventArgs e) {
        if(e.Item is CheckViewModel check && !string.IsNullOrWhiteSpace(ChecksFilter)) {
            string str = ChecksFilter.ToLower();
            e.Accepted = check.Name.ToLower().Contains(str)
                || check.FirstSelection.AllFiles.Any(f => f.Name.ToLower().Contains(str))
                || check.FirstSelection.AllProviders.Any(p => p.Name.ToLower().Contains(str))
                || check.SecondSelection.AllFiles.Any(f => f.Name.ToLower().Contains(str))
                || check.SecondSelection.AllProviders.Any(p => p.Name.ToLower().Contains(str));
        }
    }

    private void OnCheckPersistedSettingsChanged(object sender, EventArgs e) {
        HasUnsavedChanges = true;
    }

    private async Task AddCheck() {
        if(!CanEditChecks()) {
            return;
        }
        string name = await GetCheckName(
            _localization.GetLocalizedString("MainWindow.AddCheck"));
        if(name is null || !CanEditChecks()) {
            return;
        }

        var newCheck = CreateCheck();
        newCheck.Name = name;
        newCheck.PersistedSettingsChanged += OnCheckPersistedSettingsChanged;
        AllChecks.Add(newCheck);
        SelectedCheck = newCheck;
        HasUnsavedChanges = true;
    }

    private async Task RenameCheck() {
        if(!CanEditChecks()) {
            return;
        }
        CheckViewModel selectedCheck = SelectedCheck;
        string name = await GetCheckName(
            _localization.GetLocalizedString("MainWindow.RenameCheck"),
            selectedCheck.Name);
        if(name is null || !CanEditChecks()) {
            return;
        }

        selectedCheck.Name = name;
    }

    private bool CanRenameCheck() {
        return CanEditChecks() && SelectedCheck is not null;
    }

    private async Task CopyCheck() {
        if(!CanEditChecks()) {
            return;
        }
        CheckViewModel selectedCheck = SelectedCheck;
        string name = await GetCheckName(
            _localization.GetLocalizedString("MainWindow.CopyCheck"),
            selectedCheck.Name);
        if(name is null || !CanEditChecks()) {
            return;
        }

        var check = new Check {
            Name = name,
            FirstSelection = selectedCheck.FirstSelection.GetCheckSettings(),
            SecondSelection = selectedCheck.SecondSelection.GetCheckSettings()
        };
        var newCheck = CreateCheck(check);
        newCheck.PersistedSettingsChanged += OnCheckPersistedSettingsChanged;
        AllChecks.Add(newCheck);
        SelectedCheck = newCheck;
        HasUnsavedChanges = true;
    }

    private bool CanCopyCheck() {
        return CanEditChecks() && SelectedCheck is not null;
    }

    private async Task<string> GetCheckName(string title, string currentName = null) {
        var nameViewModel = new EntityNameViewModel(
            _localization,
            AllChecks.Select(c => c.Name),
            currentName,
            title);
        if(_operations is null) {
            var view = _resolutionRoot.Get<EntityNameView>();
            view.DataContext = nameViewModel;
            return view.ShowDialog() == true ? nameViewModel.Name : null;
        }

        var dialog = new EntityNameDialog(nameViewModel, _contentDialogService);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? nameViewModel.Name : null;
    }

    private void RemoveCheck(IList selectedItems) {
        if(!CanEditChecks()) {
            return;
        }
        var checks = selectedItems.OfType<CheckViewModel>().ToArray();
        bool removed = false;
        foreach(var check in checks) {
            if(AllChecks.Remove(check)) {
                check.PersistedSettingsChanged -= OnCheckPersistedSettingsChanged;
                removed = true;
            }
        }
        if(removed) {
            HasUnsavedChanges = true;
        }
    }

    private bool CanRemove(IList selectedItems) {
        return CanEditChecks() && selectedItems is not null && AllChecks?.Count > selectedItems.Count;
    }

    private async Task FindClashes() {
        if(!TryBeginOperation()) {
            return;
        }

        try {
            CheckViewModel[] selectedChecks = AllChecks.Where(item => item.IsSelected).ToArray();
            string[] reportNames = selectedChecks.Select(check => check.ReportName).ToArray();
            SaveProjectCore();
            if(_operations is null) {
                foreach(var check in selectedChecks) {
                    check.SaveClashes();
                }
            } else {
                await _operations.RunAsync(() => {
                    foreach(var check in selectedChecks) {
                        _checksRevitService.RunCheck(check);
                    }
                    return true;
                }, CancellationToken.None);
            }

            foreach(var check in selectedChecks) {
                check.HasReport = true;
            }
            _session?.NotifyReportsSaved(reportNames);
            MessageText = _localization.GetLocalizedString("MainWindow.SuccessClashDetection");
            Wait(() => {
                foreach(var check in AllChecks) {
                    check.IsSelected = false;
                }
                MessageText = null;
                CanFindClashes();
            });
        } catch(OperationCanceledException) {
        } catch(Exception ex) {
            ErrorText = ex.Message;
        } finally {
            EndOperation();
        }
    }

    private async void OnFiltersSaved(object sender, EventArgs e) {
        await RefreshFilterProvidersAsync();
    }

    private async Task RefreshFilterProvidersAsync() {
        if(!_initialized || _operations is null) {
            _filtersRefreshPending = true;
            return;
        }
        if(!TryBeginOperation()) {
            _filtersRefreshPending = true;
            return;
        }
        try {
            var providers = await _operations.RunAsync(
                () => _checksRevitService.GetFilterProviders(), CancellationToken.None);
            foreach(var check in AllChecks) {
                check.RefreshFilterProviders(providers);
            }
        } catch(OperationCanceledException) {
        } catch(Exception ex) {
            ErrorText = ex.Message;
        } finally {
            EndOperation();
        }
    }

    private void RenewConfig() {
        _checksConfig.Checks = [];
        foreach(var check in AllChecks) {
            _checksConfig.Checks.Add(new Check {
                Name = check.Name,
                FirstSelection = check.FirstSelection.GetCheckSettings(),
                SecondSelection = check.SecondSelection.GetCheckSettings()
            });
        }
        _checksConfig.RevitVersion = _checksRevitService?.RevitVersion ?? ModuleEnvironment.RevitVersion;
    }

    private void SaveConfig() {
        if(!CanEditChecks()) {
            return;
        }
        SaveProjectCore();
        MessageText = _localization.GetLocalizedString("MainWindow.SuccessSave");
        Wait(() => { MessageText = null; });
    }

    private void SaveProjectCore() {
        RenewConfig();
        if(_checksRevitService is null) {
            _checksConfig.SaveProjectConfig();
        } else {
            _checksRevitService.SaveProject(_checksConfig);
        }
        HasUnsavedChanges = false;
    }

    private async Task SaveAsConfig() {
        if(!CanEditChecks()) {
            return;
        }
        if(_operations is null) {
            RenewConfig();
            var saver = new ConfigSaverService(_revitRepository, SaveFileDialogService);
            saver.Save(_checksConfig);
            MessageText = _localization.GetLocalizedString("MainWindow.SuccessSave");
            Wait(() => { MessageText = null; });
            return;
        }

        if(!TryBeginOperation()) {
            return;
        }
        try {
            SaveFileDialogService.AddExtension = true;
            SaveFileDialogService.Filter = "ClashConfig |*.json";
            SaveFileDialogService.FilterIndex = 1;
            if(!SaveFileDialogService.ShowDialog(_checksRevitService.FileDialogPath, "config")) {
                return;
            }

            RenewConfig();
            string fileName = SaveFileDialogService.File.FullName;
            await _operations.RunAsync(() => {
                _checksRevitService.Export(_checksConfig, fileName);
                return true;
            }, CancellationToken.None);
            MessageText = _localization.GetLocalizedString("MainWindow.SuccessSave");
            Wait(() => { MessageText = null; });
        } catch(OperationCanceledException) {
        } catch(Exception ex) {
            ErrorText = ex.Message;
        } finally {
            EndOperation();
        }
    }

    private async Task LoadConfig() {
        if(!CanEditChecks()) {
            return;
        }
        if(_operations is null) {
            try {
                var configLoader = new ConfigLoaderService(
                    _revitRepository,
                    _localization,
                    OpenFileDialogService,
                    MessageBoxService);
                var config = configLoader.Load<ChecksConfig>();
                configLoader.CheckConfig(config);
                ReplaceChecks(config);
                ShowLoadMessage();
            } catch(OperationCanceledException) {
            }
            return;
        }

        if(!TryBeginOperation()) {
            return;
        }
        try {
            OpenFileDialogService.Filter = "ClashConfig |*.json";
            if(!OpenFileDialogService.ShowDialog(_checksRevitService.FileDialogPath)) {
                return;
            }

            string fileName = OpenFileDialogService.File.FullName;
            ChecksConfig config;
            string[] existingReportNames;
            try {
                var import = await _operations.RunAsync(() => {
                    ChecksConfig importedConfig = _checksRevitService.Load(fileName);
                    return new {
                        Config = importedConfig,
                        ReportNames = _checksRevitService.GetExistingReportNames(importedConfig)
                    };
                }, CancellationToken.None);
                config = import.Config;
                existingReportNames = import.ReportNames;
            } catch(pyRevitLabs.Json.JsonSerializationException) {
                ShowConfigError();
                return;
            }

            var configLoader = new ConfigLoaderService(
                _revitRepository,
                _localization,
                OpenFileDialogService,
                MessageBoxService);
            configLoader.CheckConfig(config);
            ReplaceChecks(config, existingReportNames);
            HasUnsavedChanges = true;
            ShowLoadMessage();
        } catch(OperationCanceledException) {
        } catch(Exception ex) {
            ErrorText = ex.Message;
        } finally {
            EndOperation();
        }
    }

    private void ReplaceChecks(
        ChecksConfig config,
        IEnumerable<string> existingReportNames = null) {
        var newChecks = InitializeChecks(config).ToList();
        if(existingReportNames is not null) {
            var reportNames = new HashSet<string>(existingReportNames, StringComparer.CurrentCultureIgnoreCase);
            foreach(var check in newChecks) {
                check.HasReport = reportNames.Contains(check.ReportName);
            }
        }
        var nameResolver = new NameResolver<CheckViewModel>(AllChecks, newChecks);
        SetAllChecks(nameResolver.GetCollection().OrderBy(c => c.Name));
    }

    private void ShowLoadMessage() {
        MessageText = _localization.GetLocalizedString("MainWindow.SuccessLoad");
        Wait(() => { MessageText = null; });
    }

    private void ShowConfigError() {
        MessageBoxService.Show(
            _localization.GetLocalizedString("ConfigLoader.InvalidFile"),
            _localization.GetLocalizedString("BIM"),
            MessageBoxButton.OK,
            MessageBoxImage.Error,
            MessageBoxResult.OK);
    }

    private bool HasSameNames() {
        return AllChecks.Select(item => item.Name)
            .GroupBy(item => item)
            .Any(item => item.Count() > 1);
    }

    private bool CanFindClashes() {
        if(!CanEditChecks()) {
            return false;
        }
        if(HasSameNames()) {
            ErrorText = _localization.GetLocalizedString("MainWindow.Validation.NamesDuplicated");
            return false;
        }

        var selectedChecks = AllChecks.Where(item => item.IsSelected).ToArray();
        if(selectedChecks.Length == 0) {
            ErrorText = _localization.GetLocalizedString("MainWindow.Validation.SelectAnyCheck");
            return false;
        }

        var emptyCheck = selectedChecks.FirstOrDefault(item => !item.IsFilterSelected);
        if(emptyCheck != null) {
            ErrorText = _localization.GetLocalizedString("MainWindow.Validation.EmptyFilterInCheck", emptyCheck.Name);
            return false;
        }

        emptyCheck = selectedChecks.FirstOrDefault(item => !item.IsFilesSelected);
        if(emptyCheck != null) {
            ErrorText = _localization.GetLocalizedString("MainWindow.Validation.EmptyFileInCheck", emptyCheck.Name);
            return false;
        }
        ErrorText = null;
        return true;
    }

    private void AskForSave() {
        if(MessageBoxService.Show(
               _localization.GetLocalizedString("MainWindow.SavePrompt"),
               _localization.GetLocalizedString("BIM"),
               MessageBoxButton.YesNo,
               MessageBoxImage.Question)
           == MessageBoxResult.Yes) {
            SaveClashesCommand.Execute(default);
        }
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
        if(_filtersRefreshPending && _initialized) {
            _filtersRefreshPending = false;
            _ = RefreshFilterProvidersAsync();
        }
    }

    private void Wait(Action action) {
        var timer = new DispatcherTimer {
            Interval = new TimeSpan(0, 0, 0, 3)
        };
        timer.Tick += (s, a) => { action(); timer.Stop(); };
        timer.Start();
    }
}

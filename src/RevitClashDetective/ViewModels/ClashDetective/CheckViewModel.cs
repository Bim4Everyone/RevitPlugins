using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitClashDetective.Models;
using RevitClashDetective.Models.ClashDetection;
using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Models.Filtration;
using RevitClashDetective.Models.Interfaces;
using RevitClashDetective.Services;
using RevitClashDetective.Views;

using Wpf.Ui;

namespace RevitClashDetective.ViewModels.ClashDetective;
internal class CheckViewModel : BaseViewModel, INamedEntity {
    private readonly RevitRepository _revitRepository;
    private readonly ILocalizationService _localizationService;
    private readonly SettingsConfig _settingsConfig;
    private readonly FilterContextsProvider _filterContextsProvider;
    private readonly IContentDialogService _contentDialogService;
    private readonly ClashDetectiveSession _session;
    private readonly string _documentName;
    private string _name;
    private string _errorText;
    private bool _hasReport;
    private bool _isSelected;
    private SelectionViewModel _firstSelection;
    private SelectionViewModel _secondSelection;

    public CheckViewModel(RevitRepository revitRepository,
        ILocalizationService localizationService,
        IOpenFileDialogService openFileDialogService,
        ISaveFileDialogService saveFileDialogService,
        IMessageBoxService messageBoxService,
        SettingsConfig settingsConfig,
        FilterContextsProvider filterContextsProvider,
        IContentDialogService contentDialogService,
        Check check = null,
        ClashDetectiveSession session = null,
        ChecksInitializationData initializationData = null) {

        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        OpenFileDialogService = openFileDialogService ?? throw new ArgumentNullException(nameof(openFileDialogService));
        SaveFileDialogService = saveFileDialogService ?? throw new ArgumentNullException(nameof(saveFileDialogService));
        MessageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
        _settingsConfig = settingsConfig ?? throw new ArgumentNullException(nameof(settingsConfig));
        _filterContextsProvider = filterContextsProvider
                                  ?? throw new ArgumentNullException(nameof(filterContextsProvider));
        _contentDialogService = contentDialogService ?? throw new ArgumentNullException(nameof(contentDialogService));
        _session = session;
        _documentName = initializationData?.DocumentName;
        Name = check?.Name ?? _localizationService.GetLocalizedString("MainWindow.CheckDefaultName");

        if(check == null) {
            InitializeSelections(initializationData: initializationData);
            HasReport = false;
        } else {
            InitializeFilterProviders(check, initializationData);
        }

        ShowClashesCommand = RelayCommand.Create(ShowClashes, CanShowClashes);
    }

    public event EventHandler PersistedSettingsChanged;

    public ICommand ShowClashesCommand { get; }
    public bool IsFilterSelected => FirstSelection.SelectedProviders.Any()
                                    && SecondSelection.SelectedProviders.Any()
                                    && !FirstSelection.HasMissingFilters
                                    && !SecondSelection.HasMissingFilters;
    public bool IsFilesSelected => FirstSelection.SelectedFiles.Any() && SecondSelection.SelectedFiles.Any();

    public bool IsSelected {
        get => _isSelected;
        set => RaiseAndSetIfChanged(ref _isSelected, value);
    }

    public bool HasReport {
        get => _hasReport;
        set => RaiseAndSetIfChanged(ref _hasReport, value);
    }

    public string Name {
        get => _name;
        set {
            if(_name != value) {
                RaiseAndSetIfChanged(ref _name, value);
                PersistedSettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public string ErrorText {
        get => _errorText;
        set => RaiseAndSetIfChanged(ref _errorText, value);
    }

    public SelectionViewModel FirstSelection {
        get => _firstSelection;
        set => RaiseAndSetIfChanged(ref _firstSelection, value);
    }

    public SelectionViewModel SecondSelection {
        get => _secondSelection;
        set => RaiseAndSetIfChanged(ref _secondSelection, value);
    }

    public string ReportName => $"{_documentName ?? _revitRepository.GetDocumentName()}_{Name}";

    public IOpenFileDialogService OpenFileDialogService { get; }
    public ISaveFileDialogService SaveFileDialogService { get; }
    public IMessageBoxService MessageBoxService { get; }

    /// <summary>
    /// Возвращает провайдеры для поиска коллизий. MainProviders - выборка 1 (слева), OtherProviders - выборка 2 (справа).
    /// </summary>
    /// <returns>Провайдер выборки 1 (слева) и провайдер выборки 2 (справа)</returns>
    public (List<IProvider> MainProviders, List<IProvider> OtherProviders) GetProviders() {
        List<IProvider> mainProviders;
        List<IProvider> otherProviders;
        if(FirstSelection.SelectedFiles.Any(item => item.Name.Equals(_revitRepository.GetDocumentName()))) {
            mainProviders = FirstSelection
                .GetProviders()
                .ToList();
            otherProviders = SecondSelection
                .GetProviders()
                .ToList();
        } else {
            mainProviders = SecondSelection
                .GetProviders()
                .ToList();
            otherProviders = FirstSelection
                .GetProviders()
                .ToList();
        }
        return (mainProviders, otherProviders);
    }

    public void RefreshFilterProviders(IEnumerable<FilterProviderViewModel> providers) {
        FilterProviderViewModel[] providerArray = providers.ToArray();
        FirstSelection.RefreshProviders(providerArray);
        SecondSelection.RefreshProviders(providerArray);
        UpdateValidationError();
    }

    public List<ClashModel> GetClashes() {
        (var mainProviders, var otherProviders) = GetProviders();

        var clashDetector = new ClashDetector(_revitRepository, mainProviders, otherProviders);
        return clashDetector.FindClashes();
    }

    public void SaveClashes() {
        var config = ClashesConfig.GetClashesConfig(_revitRepository.GetObjectName(), ReportName);
        var oldClashes = ClashesConfig.GetClashesConfig(_revitRepository.GetObjectName(), $"{_revitRepository.GetDocumentName()}_{Name}").Clashes;
        var newClashes = GetClashes();
        config.Clashes = ClashesMarker.MarkSolvedClashes(newClashes, oldClashes).ToList();
        config.SaveProjectConfig();
    }

    private void InitializeSelections(
        Check check = null,
        ChecksInitializationData initializationData = null) {
        FirstSelection = new SelectionViewModel(_revitRepository,
            _filterContextsProvider,
            _localizationService,
            _contentDialogService,
            check?.FirstSelection,
            initializationData);
        SecondSelection = new SelectionViewModel(_revitRepository,
            _filterContextsProvider,
            _localizationService,
            _contentDialogService,
            check?.SecondSelection,
            initializationData);
        FirstSelection.PersistedSettingsChanged += OnPersistedSettingsChanged;
        SecondSelection.PersistedSettingsChanged += OnPersistedSettingsChanged;
    }

    private void InitializeFilterProviders(
        Check check,
        ChecksInitializationData initializationData = null) {
        InitializeSelections(check, initializationData);

        UpdateValidationError();

        if(initializationData is not null) {
            HasReport = initializationData.ExistingReportNames.Contains(ReportName);
        } else if(ClashesConfig.GetClashesConfig(_revitRepository.GetObjectName(), ReportName).Clashes.Count > 0) {
            HasReport = true;
        }
    }

    private void UpdateValidationError() {
        ErrorText = null;
        string firstFiles = FirstSelection.GetMissedFiles();
        if(!string.IsNullOrEmpty(firstFiles)) {
            ErrorText = _localizationService.GetLocalizedString("MainWindow.Validation.MissingFiles1", firstFiles)
                + Environment.NewLine;
        }
        string firstFilters = FirstSelection.GetMissedFilters();
        if(!string.IsNullOrEmpty(firstFilters)) {
            ErrorText += _localizationService.GetLocalizedString("MainWindow.Validation.MissingFilters1", firstFilters)
                + Environment.NewLine;
        }

        string secondFiles = SecondSelection.GetMissedFiles();
        if(!string.IsNullOrEmpty(secondFiles)) {
            ErrorText += _localizationService.GetLocalizedString("MainWindow.Validation.MissingFiles2", secondFiles)
                + Environment.NewLine;
        }
        string secondFilters = SecondSelection.GetMissedFilters();
        if(!string.IsNullOrEmpty(secondFilters)) {
            ErrorText += _localizationService.GetLocalizedString("MainWindow.Validation.MissingFilters2", secondFilters)
                + Environment.NewLine;
        }
    }

    private void OnPersistedSettingsChanged(object sender, EventArgs e) {
        PersistedSettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowClashes() {
        if(_session is null) {
            new GetClashesCommand().ExecuteCommand(_revitRepository.UiApplication, ReportName);
        } else {
            _session.RequestReport(ReportName);
        }
    }

    private bool CanShowClashes() {
        return HasReport;
    }
}

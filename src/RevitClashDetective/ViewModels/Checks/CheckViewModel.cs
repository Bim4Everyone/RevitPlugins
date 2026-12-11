using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitClashDetective.Models;
using RevitClashDetective.Models.Interfaces;
using RevitClashDetective.Services;

using Wpf.Ui;

namespace RevitClashDetective.ViewModels.Checks;
internal class CheckViewModel : BaseViewModel, INamedEntity {
    private readonly ILocalizationService _localizationService;
    private readonly ClashDetectiveSession _session;
    private readonly string _documentName;
    private string _name;
    private string _errorText;
    private bool _hasReport;
    private bool _isSelected;
    private SelectionViewModel _firstSelection;
    private SelectionViewModel _secondSelection;

    public CheckViewModel(
        ILocalizationService localizationService,
        IContentDialogService contentDialogService,
        ClashDetectiveSession session,
        ChecksInitializationData initializationData,
        IReadOnlyList<FilterProviderViewModel> providers,
        Check check = null) {
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _documentName = initializationData.DocumentName;
        Name = check?.Name ?? _localizationService.GetLocalizedString("MainWindow.CheckDefaultName");

        FirstSelection = new SelectionViewModel(localizationService,
            contentDialogService, initializationData.Files, providers, check?.FirstSelection);
        SecondSelection = new SelectionViewModel(localizationService,
            contentDialogService, initializationData.Files, providers, check?.SecondSelection);
        FirstSelection.PersistedSettingsChanged += OnPersistedSettingsChanged;
        SecondSelection.PersistedSettingsChanged += OnPersistedSettingsChanged;
        if(check is not null) {
            UpdateValidationError();
            HasReport = initializationData.ExistingReportNames.Contains(ReportName);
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

    public string ReportName => $"{_documentName}_{Name}";

    public void RefreshFilterProviders(IReadOnlyList<FilterProviderViewModel> providers) {
        FirstSelection.RefreshProviders(providers);
        SecondSelection.RefreshProviders(providers);
        UpdateValidationError();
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
        _session.RequestReport(ReportName);
    }

    private bool CanShowClashes() {
        return HasReport;
    }
}

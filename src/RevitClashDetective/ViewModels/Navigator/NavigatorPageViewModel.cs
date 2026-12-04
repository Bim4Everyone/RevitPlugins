using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

using dosymep.Bim4Everyone;
using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitClashDetective.Models;
using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Models.Filtration;
using RevitClashDetective.Models.RevitClashReport;
using RevitClashDetective.Services;
using RevitClashDetective.Services.ReportsMerging;
using RevitClashDetective.Services.RevitViewSettings;
using RevitClashDetective.ViewModels.Common;
using RevitClashDetective.ViewModels.Navigator.ClashList;
using RevitClashDetective.ViewModels.Settings;
using RevitClashDetective.Views.Common;
using RevitClashDetective.Views.Navigator;

using Wpf.Ui;
using Wpf.Ui.Controls;

namespace RevitClashDetective.ViewModels.Navigator;

internal class NavigatorPageViewModel : BaseViewModel, IDisposable {
    private readonly RevitRepository _revitRepository;
    private readonly ILocalizationService _localizationService;
    private readonly IContentDialogService _contentDialogService;
    private readonly SettingsConfig _settingsConfig;
    private readonly FilterContextsProvider _filterContextsProvider;
    private readonly ClashDetectiveSession _session;
    private readonly IModelessRevitOperations _operations;
    private readonly string _reportsDirectory;
    private ReportViewModel _selectedFile;
    private ObservableCollection<ReportViewModel> _reports;
    private bool _isDetailsPanelExpanded = true;
    private GridLength _listColumnWidth = new(3, GridUnitType.Star);
    private GridLength _detailsColumnWidth = new(2, GridUnitType.Star);
    private GridLength _savedListWidth;
    private GridLength _savedDetailsWidth;

    public NavigatorPageViewModel(
        RevitRepository revitRepository,
        IOpenFileDialogService openFileDialogService,
        ISaveFileDialogService saveFileDialogService,
        IMessageBoxService messageBoxService,
        ILocalizationService localizationService,
        IContentDialogService contentDialogService,
        SettingsConfig settingsConfig,
        FilterContextsProvider filterContextsProvider,
        ClashListViewModel clashList,
        ClashDetectiveSession session,
        IModelessRevitOperations operations,
        string reportName = null) {

        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        OpenFileDialogService = openFileDialogService
            ?? throw new ArgumentNullException(nameof(openFileDialogService));
        SaveFileDialogService = saveFileDialogService
            ?? throw new ArgumentNullException(nameof(saveFileDialogService));
        MessageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _contentDialogService = contentDialogService
            ?? throw new ArgumentNullException(nameof(contentDialogService));
        _settingsConfig = settingsConfig ?? throw new ArgumentNullException(nameof(settingsConfig));
        if(!_settingsConfig.IsDetailsPanelExpanded) {
            SetDetailsPanelExpanded(false);
        }
        _filterContextsProvider = filterContextsProvider
            ?? throw new ArgumentNullException(nameof(filterContextsProvider));
        ClashList = clashList ?? throw new ArgumentNullException(nameof(clashList));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _reportsDirectory = GetReportsDirectory();
        Reports = [];
        EditableClashStatuses = [
            new ClashStatusViewModel(_localizationService, ClashStatus.Active),
            new ClashStatusViewModel(_localizationService, ClashStatus.Analized),
            new ClashStatusViewModel(_localizationService, ClashStatus.Solved)
        ];

        InitializeReports(reportName);

        if(_session is not null) {
            _session.ReportsSaved += OnReportsSaved;
            _session.ReportRequested += OnReportRequested;
        }

        OpenClashDetectorCommand = RelayCommand.Create(OpenClashDetector, CanOpenClashDetector);
        LoadCommand = RelayCommand.CreateAsync(LoadAsync);
        SaveAllReportsCommand = RelayCommand.Create(SaveAllReports, () => Reports.Count > 0);
        DeleteCommand = RelayCommand.CreateAsync(DeleteAsync, CanDelete);
        OpenReportsFolderCommand = RelayCommand.Create(OpenReportsFolder);
        SelectClashCommand = RelayCommand.Create<IClashViewModel>(SelectClash, CanSelectClash);
        EditCommentsCommand = RelayCommand.CreateAsync<ICommentable>(ShowCommentsAsync, CanEditComments);
        RenameClashCommand = RelayCommand.CreateAsync<IClashViewModel>(
            RenameClashAsync, clash => clash is ClashViewModel);
        ToggleDetailsPanelCommand = RelayCommand.Create(ToggleDetailsPanel);
        OpenViewSettingsCommand = RelayCommand.CreateAsync(OpenViewSettingsAsync);
        OpenParamsDialogCommand = RelayCommand.CreateAsync(OpenParamsDialogAsync);
    }


    public ICommand SelectClashCommand { get; }
    public ICommand EditCommentsCommand { get; }
    public ICommand RenameClashCommand { get; }
    public ICommand ToggleDetailsPanelCommand { get; }
    public ICommand OpenViewSettingsCommand { get; }
    public ICommand OpenParamsDialogCommand { get; }
    public int ParamsCount => _settingsConfig.ParamNames.Length;

    private async Task OpenViewSettingsAsync() {
        var vm = CreateSettings();
        if(await new ViewSettingsDialog(vm, _contentDialogService).ShowAsync() == ContentDialogResult.Primary) {
            vm.AcceptViewCommand.Execute(null);
        }
    }

    private async Task OpenParamsDialogAsync() {
        var vm = CreateSettings();
        if(await new NavigatorParamsDialog(vm, _contentDialogService).ShowAsync() != ContentDialogResult.Primary) {
            return;
        }

        vm.AcceptViewCommand.Execute(null);
        ClashList.ResetProperties(_settingsConfig.ParamNames, () => {
            foreach(var report in Reports) {
                report.ResetAdditionalParams();
            }
        });

        RaisePropertyChanged(nameof(ParamsCount));
    }

    private SettingsViewModel CreateSettings() {
        var vm = new SettingsViewModel(_revitRepository, _settingsConfig, _localizationService);
        vm.LoadViewCommand.Execute(null);
        return vm;
    }

    public bool IsDetailsPanelExpanded {
        get => _isDetailsPanelExpanded;
        private set => RaiseAndSetIfChanged(ref _isDetailsPanelExpanded, value);
    }

    public GridLength ListColumnWidth {
        get => _listColumnWidth;
        set => RaiseAndSetIfChanged(ref _listColumnWidth, value);
    }

    public GridLength DetailsColumnWidth {
        get => _detailsColumnWidth;
        set => RaiseAndSetIfChanged(ref _detailsColumnWidth, value);
    }

    private void ToggleDetailsPanel() {
        SetDetailsPanelExpanded(!IsDetailsPanelExpanded);
        _settingsConfig.IsDetailsPanelExpanded = IsDetailsPanelExpanded;
        _settingsConfig.SaveProjectConfig();
    }

    private void SetDetailsPanelExpanded(bool expanded) {
        if(!expanded) {
            _savedListWidth = ListColumnWidth;
            _savedDetailsWidth = DetailsColumnWidth;
            ListColumnWidth = new GridLength(1, GridUnitType.Star);
            DetailsColumnWidth = new GridLength(0);
        } else {
            ListColumnWidth = _savedListWidth;
            DetailsColumnWidth = _savedDetailsWidth;
        }

        IsDetailsPanelExpanded = expanded;
    }

    private async Task RenameClashAsync(IClashViewModel clash) {
        var vm = new EntityNameViewModel(_localizationService, [], clash.ClashName);
        if(await new ClashRenameDialog(vm, _contentDialogService).ShowAsync() == ContentDialogResult.Primary) {
            clash.ClashName = vm.Name.Trim();
        }
    }
    public IReadOnlyCollection<ClashStatusViewModel> EditableClashStatuses { get; }
    public ClashListViewModel ClashList { get; }
    public ICommand OpenClashDetectorCommand { get; }
    public ICommand LoadCommand { get; }
    public ICommand SaveAllReportsCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand OpenReportsFolderCommand { get; }
    public IOpenFileDialogService OpenFileDialogService { get; }
    public ISaveFileDialogService SaveFileDialogService { get; }
    public IMessageBoxService MessageBoxService { get; }

    public ObservableCollection<ReportViewModel> Reports {
        get => _reports;
        set => RaiseAndSetIfChanged(ref _reports, value);
    }

    public ReportViewModel SelectedReport {
        get => _selectedFile;
        set {
            if(ReferenceEquals(_selectedFile, value)) {
                return;
            }

            if(_selectedFile is not null) {
                _selectedFile.PropertyChanged -= OnSelectedReportChanged;
                _selectedFile.ClashesChanged -= OnSelectedReportClashesChanged;
            }

            RaiseAndSetIfChanged(ref _selectedFile, value);
            if(_selectedFile is not null) {
                _selectedFile.PropertyChanged += OnSelectedReportChanged;
                _selectedFile.ClashesChanged += OnSelectedReportClashesChanged;
            }

            UpdateClashSource();
        }
    }

    private void OnSelectedReportChanged(object sender, PropertyChangedEventArgs e) {
        if(e.PropertyName == nameof(ReportViewModel.GuiClashes)) {
            UpdateClashSource();
        }
    }

    private void UpdateClashSource() {
        var report = SelectedReport;
        var previousSelection = report?.SelectedGuiClash;
        ClashList.SetSource(report?.GuiClashes ?? []);
        if(report is null) {
            return;
        }

        var view = ClashList.Clashes.View;
        report.SelectedGuiClash = previousSelection is not null && view?.Contains(previousSelection) == true
            ? previousSelection
            : view?.OfType<IClashViewModel>().FirstOrDefault();
    }

    private void OnSelectedReportClashesChanged(object sender, EventArgs e) {
        ClashList.RefreshAfterClashChange();
    }

    private string GetReportsDirectory() {
        return Path.Combine(
            RevitRepository.LocalProfilePath,
            ModuleEnvironment.RevitVersion,
            nameof(RevitClashDetective),
            _revitRepository.GetObjectName());
    }

    private void InitializeReports(string reportName) {
        if(!Directory.Exists(_reportsDirectory)) {
            return;
        }

        ICollection<ReportViewModel> reports;
        if(reportName != null) {
            reports = GetReports(Path.Combine(_reportsDirectory, reportName + ".json"));
        } else {
            reports = Directory.GetFiles(_reportsDirectory, "*.json")
                .SelectMany(GetReports)
                .ToArray();
        }

        SetReports(reports);
    }

    private void OpenClashDetector() {
        _session?.RequestChecks();
    }

    private bool CanOpenClashDetector() {
        return _session is not null;
    }

    private void OpenReportsFolder() {
        Directory.CreateDirectory(_reportsDirectory);
        Process.Start("explorer.exe", $"\"{_reportsDirectory}\"");
    }

    /// <summary>
    /// Загружает отчеты из заданного файла.
    /// </summary>
    /// <param name="reportPath">Путь к файлу отчета. Например, xml из нэвиса или json из ревита.</param>
    /// <returns>Коллекция отчетов из заданного файла.</returns>
    private IList<ReportViewModel> GetReports(string reportPath) {
        return ReportLoader.GetReports(_revitRepository, reportPath)
            .Select(r => new ReportViewModel(
                _revitRepository,
                r.Name,
                _localizationService,
                OpenFileDialogService,
                SaveFileDialogService,
                MessageBoxService,
                _contentDialogService,
                _settingsConfig,
                _filterContextsProvider,
                _session,
                _operations,
                r.Clashes?.ToArray() ?? []))
            .ToArray();
    }

    private async Task LoadAsync() {
        string path = _revitRepository.GetFileDialogPath();
        if(!OpenFileDialogService.ShowDialog(path)) {
            return;
        }

        var existingReportsSet = new ReportSet(Reports);
        var importingReports = GetReports(OpenFileDialogService.File.FullName);
        var importingReportsSet = new ReportSet(importingReports);
        var reportsIntersection = existingReportsSet.Intersect(importingReportsSet);
        var namesResolver = new ReportsIntersectionResolver();
        if(reportsIntersection.HasIntersection) {
            var loadMode = new LoadModeViewModel(
                _localizationService,
                string.Join(", ", reportsIntersection.LeftInnerSet.Reports.Select(r => r.Name)));
            if(await new LoadModeDialog(loadMode, _contentDialogService).ShowAsync() != ContentDialogResult.Primary) {
                return;
            }
            switch(loadMode.GetSelectedMode()) {
                case ReportsLoadMode.Merge: {
                    if(!await MergeReportsAsync(reportsIntersection)) {
                        return;
                    }
                    break;
                }
                case ReportsLoadMode.Replace: {
                    SetReports(namesResolver.Replace(reportsIntersection));
                    break;
                }
                case ReportsLoadMode.CopyAndRename: {
                    SetReports(namesResolver.CopyAndRename(reportsIntersection));
                    break;
                }
            }
        } else {
            SetReports(Reports.Union(importingReports));
        }

        _revitRepository.CommonConfig.LastRunPath = OpenFileDialogService.File.DirectoryName;
        _revitRepository.CommonConfig.SaveProjectConfig();
    }

    /// <returns>True, если отчеты объединены, иначе False</returns>
    private async Task<bool> MergeReportsAsync(ReportSetsIntersectionResult reportsIntersection) {
        var vm = new ReportsMergeViewModel(
            _revitRepository,
            _localizationService,
            reportsIntersection,
            SelectClashCommand);
        if(vm.VisibleReports.Any(r => r.Items.Count > 0)
            && await new ReportsMergeDialog(vm, _contentDialogService).ShowAsync() != ContentDialogResult.Primary) {
            return false;
        }

        SetReports(vm.GetMergeResult());
        return true;
    }

    private void SetReports(IEnumerable<ReportViewModel> reports) {
        Reports = new ObservableCollection<ReportViewModel>(reports.OrderBy(r => r.Name));
        SelectedReport = null;
        SelectedReport = Reports.FirstOrDefault();
    }

    private void SaveAllReports() {
        var errors = new List<string>();
        foreach(var report in Reports) {
            try {
                report.Save();
            } catch(Exception exception) {
                errors.Add($"{report.Name}: {exception.Message}");
            }
        }

        if(errors.Count > 0) {
            MessageBoxService.Show(
                string.Join(Environment.NewLine, errors),
                _localizationService.GetLocalizedString("Navigator.Title"),
                System.Windows.MessageBoxButton.OK,
                MessageBoxImage.Error,
                System.Windows.MessageBoxResult.OK);
        }
    }

    public bool SelectReport(string reportName) {
        if(string.IsNullOrEmpty(reportName)) {
            return false;
        }

        var report = Reports.FirstOrDefault(r => r.Name == reportName);
        if(report is null) {
            MessageBoxService.Show(
                _localizationService.GetLocalizedString("NavigatorPage.ReportNotFound", reportName),
                _localizationService.GetLocalizedString("Navigator.Title"),
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information,
                System.Windows.MessageBoxResult.OK);
            return false;
        }

        SelectedReport = report;
        return true;
    }

    public void RefreshSavedReports(IReadOnlyList<string> reportNames) {
        if(reportNames is null || reportNames.Count == 0) {
            return;
        }

        var loadedReports = new List<ReportViewModel>();
        foreach(string reportName in reportNames) {
            string path = Path.Combine(_reportsDirectory, reportName + ".json");
            if(!File.Exists(path)) {
                continue;
            }

            try {
                loadedReports.AddRange(GetReports(path));
            } catch {
                // skip reports that cannot be loaded
            }
        }

        ApplyRefreshedReports(loadedReports);
    }

    private void ApplyRefreshedReports(IEnumerable<ReportViewModel> loadedReports) {
        var loadedByName = loadedReports.ToDictionary(r => r.Name);
        var existingByName = Reports.ToDictionary(r => r.Name);
        var newReportsList = new List<ReportViewModel>();
        var conflictNames = new List<string>();
        var comparer = new ClashIdDocComparer();
        ReportViewModel newSelectedReport = SelectedReport;

        foreach(var existing in Reports) {
            if(loadedByName.TryGetValue(existing.Name, out var loaded)) {
                if(existing.HasUnsavedChanges) {
                    newReportsList.Add(existing);
                    conflictNames.Add(existing.Name);
                } else {
                    if(existing.SelectedGuiClash is ClashViewModel previouslySelected) {
                        loaded.SelectedGuiClash = loaded.GuiClashes.OfType<ClashViewModel>()
                            .FirstOrDefault(clash => comparer.Equals(clash, previouslySelected));
                    }
                    newReportsList.Add(loaded);
                    if(ReferenceEquals(SelectedReport, existing)) {
                        newSelectedReport = loaded;
                    }
                }
            } else {
                newReportsList.Add(existing);
            }
        }

        foreach(var loaded in loadedReports) {
            if(!existingByName.ContainsKey(loaded.Name)) {
                newReportsList.Add(loaded);
            }
        }

        Reports = new ObservableCollection<ReportViewModel>(newReportsList.OrderBy(r => r.Name));
        SelectedReport = null;
        SelectedReport = newSelectedReport;

        if(conflictNames.Count > 0) {
            string names = string.Join(", ", conflictNames);
            MessageBoxService.Show(
                _localizationService.GetLocalizedString("NavigatorPage.ReportConflict", names),
                _localizationService.GetLocalizedString("Navigator.Title"),
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information,
                System.Windows.MessageBoxResult.OK);
        }
    }

    private void OnReportsSaved(object sender, ReportsSavedEventArgs e) {
        RefreshSavedReports(e.ReportNames);
    }

    private void OnReportRequested(object sender, ReportRequestedEventArgs e) {
        var dispatcher = Application.Current?.Dispatcher;
        if(dispatcher is null) {
            if(_session.IsDisposed) {
                return;
            }
            SelectReport(e.ReportName);
        } else {
            dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => {
                if(_session.IsDisposed) {
                    return;
                }
                SelectReport(e.ReportName);
            });
        }
    }

    public void Dispose() {
        if(_session is not null) {
            _session.ReportsSaved -= OnReportsSaved;
            _session.ReportRequested -= OnReportRequested;
        }
    }

    private async Task DeleteAsync() {
        var report = SelectedReport;
        if(report is null) {
            return;
        }

        var dialog = new CompactContentDialog(_contentDialogService.GetDialogHost()) {
            Title = _localizationService.GetLocalizedString("Navigator.DeleteTitle"),
            Content = _localizationService.GetLocalizedString("Navigator.DeleteReportPrompt", report.Name),
            PrimaryButtonText = _localizationService.GetLocalizedString("Delete"),
            CloseButtonText = _localizationService.GetLocalizedString("Cancel")
        };
        if(await dialog.ShowAsync() != ContentDialogResult.Primary
           || !Reports.Any(existing => ReferenceEquals(existing, report))) {
            return;
        }

        bool wasSelected = ReferenceEquals(SelectedReport, report);
        DeleteConfig(report.GetUpdatedConfig());
        Reports.Remove(report);
        if(wasSelected) {
            SelectedReport = Reports.FirstOrDefault();
        }
    }

    private void DeleteConfig(ClashesConfig config) {
        if(File.Exists(config.ProjectConfigPath)
            && config.ProjectConfigPath.EndsWith(".json", StringComparison.CurrentCultureIgnoreCase)) {
            File.Delete(config.ProjectConfigPath);
        }
    }

    private bool CanDelete() {
        return SelectedReport != null;
    }

    private void SelectClash(IClashViewModel clash) {
        var settings = new ClashViewSettings(_revitRepository, _localizationService, clash, _settingsConfig);
        var elements = clash.GetElements();
        _revitRepository.SelectAndShowElement(elements, settings);
        clash.Visited = true;
    }

    private bool CanSelectClash(IClashViewModel p) {
        return p != null && p.GetElements().Count > 0;
    }

    private async Task ShowCommentsAsync(ICommentable commentable) {
        var dialog = new CommentsDialog(commentable, _contentDialogService) {
            Title = _localizationService.GetLocalizedString("Navigator.ClashComments", commentable.CommentsTitle)
        };
        await dialog.ShowAsync();
    }

    private bool CanEditComments(ICommentable commentable) {
        return commentable is not null && commentable.CanEditComments;
    }
}

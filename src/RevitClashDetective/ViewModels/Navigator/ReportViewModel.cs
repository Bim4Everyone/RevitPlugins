using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

using dosymep.Revit.Geometry;
using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitClashDetective.Models;
using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Models.Filtration;
using RevitClashDetective.Models.Interfaces;
using RevitClashDetective.Services;
using RevitClashDetective.Services.ReportsMerging;
using RevitClashDetective.ViewModels.Checks;
using RevitClashDetective.ViewModels.Services;

using Wpf.Ui;

namespace RevitClashDetective.ViewModels.Navigator;
internal class ReportViewModel : BaseViewModel, INamedEntity, IEquatable<ReportViewModel> {
    private RevitRepository _revitRepository;

    private string _name;
    private bool _hasUnsavedChanges;
    private bool _isApplyingStatus;
    private List<ClashViewModel> _allClashes;
    private ObservableCollection<ClashViewModel> _clashes;
    private IClashViewModel _selectedGuiClash;
    private ObservableCollection<IClashViewModel> _guiClashes;
    private ObservableCollection<IClashViewModel> _selectedGuiClashes = [];
    private double _firstIntersectionPercentage;
    private double _secondIntersectionPercentage;
    private bool _showImaginaryClashes;
    private ImaginaryFirstClashViewModel[] _imaginaryFirstClashes;
    private ImaginarySecondClashViewModel[] _imaginarySecondClashes;
    private readonly ILocalizationService _localization;
    private readonly IContentDialogService _contentDialogService;
    private readonly SettingsConfig _settingsConfig;
    private readonly FilterContextsProvider _filterContextsProvider;
    private readonly ClashDetectiveSession _session;
    private readonly IModelessRevitOperations _operations;

    public ReportViewModel(RevitRepository revitRepository,
        string name,
        ILocalizationService localization,
        IOpenFileDialogService openFileDialogService,
        ISaveFileDialogService saveFileDialogService,
        IMessageBoxService messageBoxService,
        IContentDialogService contentDialogService,
        SettingsConfig settingsConfig,
        FilterContextsProvider filterContextsProvider,
        ClashDetectiveSession session,
        IModelessRevitOperations operations,
        ICollection<ClashModel> clashes) {

        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        OpenFileDialogService = openFileDialogService ?? throw new ArgumentNullException(nameof(openFileDialogService));
        SaveFileDialogService = saveFileDialogService ?? throw new ArgumentNullException(nameof(saveFileDialogService));
        MessageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
        _contentDialogService = contentDialogService ?? throw new ArgumentNullException(nameof(contentDialogService));
        _settingsConfig = settingsConfig ?? throw new ArgumentNullException(nameof(settingsConfig));
        _filterContextsProvider = filterContextsProvider
            ?? throw new ArgumentNullException(nameof(filterContextsProvider));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));

        ClashStatuses = new ReadOnlyCollection<ClashStatusViewModel>([
            new ClashStatusViewModel(_localization, ClashStatus.Active),
            new ClashStatusViewModel(_localization, ClashStatus.Analized),
            new ClashStatusViewModel(_localization, ClashStatus.Solved),
            new ClashStatusViewModel(_localization, ClashStatus.Imaginary),
        ]);

        Initialize(revitRepository, name);
        if(clashes is null) {
            throw new ArgumentNullException(nameof(clashes));
        }

        InitializeClashes(clashes);
    }


    public IReadOnlyCollection<ClashStatusViewModel> ClashStatuses { get; }

    public string Name {
        get => _name;
        set => RaiseAndSetIfChanged(ref _name, value);
    }

    public bool HasUnsavedChanges {
        get => _hasUnsavedChanges;
        private set => RaiseAndSetIfChanged(ref _hasUnsavedChanges, value);
    }

    public IClashViewModel SelectedGuiClash {
        get => _selectedGuiClash;
        set => RaiseAndSetIfChanged(ref _selectedGuiClash, value);
    }

    public ObservableCollection<IClashViewModel> GuiClashes {
        get => _guiClashes;
        private set {
            foreach(var clash in _guiClashes ?? []) {
                clash.PropertyChanged -= OnGuiClashPropertyChanged;
            }
            RaiseAndSetIfChanged(ref _guiClashes, value);
            foreach(var clash in _guiClashes ?? []) {
                clash.PropertyChanged += OnGuiClashPropertyChanged;
            }
        }
    }

    public ObservableCollection<IClashViewModel> SelectedGuiClashes {
        get => _selectedGuiClashes;
        set => RaiseAndSetIfChanged(ref _selectedGuiClashes, value);
    }

    public double FirstIntersectionPercentage {
        get => _firstIntersectionPercentage;
        private set => RaiseAndSetIfChanged(ref _firstIntersectionPercentage, value);
    }

    public double SecondIntersectionPercentage {
        get => _secondIntersectionPercentage;
        private set => RaiseAndSetIfChanged(ref _secondIntersectionPercentage, value);
    }

    public bool ShowImaginaryClashes {
        get => _showImaginaryClashes;
        set => RaiseAndSetIfChanged(ref _showImaginaryClashes, value);
    }

    public ICommand SaveAsCommand { get; private set; }

    public ICommand ShowImaginaryClashesChangedCommand { get; private set; }

    public ICommand PickFirstElementsCommand { get; private set; }

    public ICommand PickSecondElementsCommand { get; private set; }

    public ICommand PickBothElementsCommand { get; private set; }

    public ICommand SelectClashesCommand { get; private set; }

    public IOpenFileDialogService OpenFileDialogService { get; }

    public ISaveFileDialogService SaveFileDialogService { get; }

    public IMessageBoxService MessageBoxService { get; }

    private ObservableCollection<ClashViewModel> Clashes {
        get => _clashes;
        set => RaiseAndSetIfChanged(ref _clashes, value);
    }

    public ClashesConfig GetUpdatedConfig() {
        var config = ClashesConfig.GetClashesConfig(_revitRepository.GetObjectName(), Name);

        var notValidClashes = _allClashes.Except(Clashes)
                                         .Select(item => item.GetClashModel());

        config.Clashes = Clashes.Select(item => item.GetClashModel())
            .Union(notValidClashes)
            .ToList();

        return config;
    }

    public override bool Equals(object obj) {
        return Equals(obj as ReportViewModel);
    }

    public override int GetHashCode() {
        int hashCode = 1681366416;
        hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(Name);
        return hashCode;
    }

    public bool Equals(ReportViewModel other) {
        return other != null
            && Name == other.Name;
    }

    public ICollection<ClashViewModel> GetClashes() {
        return _allClashes ?? [];
    }

    public event EventHandler ClashesChanged;

    public void ResetClashes(IEnumerable<ClashViewModel> clashes) {
        ShowImaginaryClashes = false;
        foreach(var clash in _allClashes ?? []) {
            clash.Changed -= OnClashChanged;
        }
        _allClashes = clashes.ToList();
        foreach(var clash in _allClashes) {
            clash.Changed += OnClashChanged;
        }
        var documentNames = _revitRepository.DocInfos.Select(item => item.Doc.Title).ToList();
        Clashes = new ObservableCollection<ClashViewModel>(_allClashes.Where(item => IsValid(documentNames, item)));

        var rows = new ObservableCollection<IClashViewModel>(Clashes.OrderBy(c => c.ClashName));
        SetAdditionalParamValues(rows);
        GuiClashes = rows;
        SetIntersectionPercentage(GuiClashes);
    }

    public void ApplyMergedClashes(IEnumerable<ClashViewModel> clashes) {
        var mergedClashes = clashes.ToList();
        var previousClashes = new HashSet<ClashViewModel>(_allClashes, new ClashIdDocComparer());
        if(_allClashes.Count == mergedClashes.Count && previousClashes.SetEquals(mergedClashes)) {
            return;
        }
        HasUnsavedChanges = true;
        ResetClashes(mergedClashes);
    }

    /// <summary>
    /// Обновляет значения дополнительных параметров элементов после изменения списка параметров в настройках
    /// </summary>
    public void ResetAdditionalParams() {
        SetAdditionalParamValues([.. Clashes]);
        SetAdditionalParamValues(_imaginaryFirstClashes ?? []);
        SetAdditionalParamValues(_imaginarySecondClashes ?? []);
    }

    private void Initialize(RevitRepository revitRepository, string name) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        Name = name ?? throw new ArgumentNullException(nameof(name));

        SaveAsCommand = RelayCommand.Create(SaveAs);
        ShowImaginaryClashesChangedCommand = RelayCommand.Create(ShowImaginaryClashesChanged);
        PickFirstElementsCommand = RelayCommand.CreateAsync<IList>(
            rows => PickElementsAsync(rows, clash => [clash.GetFirstElement()]), CanPickElements);
        PickSecondElementsCommand = RelayCommand.CreateAsync<IList>(
            rows => PickElementsAsync(rows, clash => [clash.GetSecondElement()]), CanPickElements);
        PickBothElementsCommand = RelayCommand.CreateAsync<IList>(
            rows => PickElementsAsync(rows, clash => clash.GetElements()), CanPickElements);
        SelectClashesCommand = RelayCommand.Create<IList>(SelectClashes);
    }

    public void Save() {
        GetUpdatedConfig().SaveProjectConfig();
        HasUnsavedChanges = false;
    }

    private void SaveAs() {
        var config = GetUpdatedConfig();
        var saver = new ConfigSaverService(_revitRepository, SaveFileDialogService);
        saver.Save(config);
    }

    private void InitializeClashes(IEnumerable<ClashModel> clashModels) {
        ResetClashes(clashModels.Select(item => new ClashViewModel(_revitRepository, item, _localization)));
    }

    private bool IsValid(List<string> documentNames, ClashViewModel clash) {
        return clash.Clash.IsValid(documentNames);
    }

    private void SetIntersectionPercentage(ICollection<IClashViewModel> clashes) {
        double firstTotalVolume = clashes
            .Select(GetFirstElementViewModel)
            .Where(v => v is not null)
            .Distinct()
            .Sum(e => e.ElementVolume);
        double secondTotalVolume = clashes
            .Select(GetSecondElementViewModel)
            .Where(v => v is not null)
            .Distinct()
            .Sum(e => e.ElementVolume);
        double collisionTotalVolume = clashes.Select(c => c.IntersectionVolume).Sum();

        FirstIntersectionPercentage = Math.Round(collisionTotalVolume / firstTotalVolume * 100, 2);
        SecondIntersectionPercentage = Math.Round(collisionTotalVolume / secondTotalVolume * 100, 2);
    }

    private void SetAdditionalParamValues(ICollection<IClashViewModel> clashes) {
        foreach(var clash in clashes) {
            clash.SetElementParams(_settingsConfig.ParamNames);
        }
    }

    private ElementViewModel GetFirstElementViewModel(IClashViewModel clash) {
        try {
            return new ElementViewModel(clash.GetFirstElement(), clash.FirstElementVolume);
        } catch(NotSupportedException) {
            return null;
        }
    }

    private ElementViewModel GetSecondElementViewModel(IClashViewModel clash) {
        try {
            return new ElementViewModel(clash.GetSecondElement(), clash.SecondElementVolume);
        } catch(NotSupportedException) {
            return null;
        }
    }

    private void ShowImaginaryClashesChanged() {
        if(ShowImaginaryClashes) {
            FindImaginaryClashes();
            GuiClashes = new ObservableCollection<IClashViewModel>(
                [.. Clashes, .. _imaginaryFirstClashes, .. _imaginarySecondClashes]);
        } else {
            GuiClashes = new ObservableCollection<IClashViewModel>(Clashes);
        }
        SetIntersectionPercentage(GuiClashes);
    }

    private CheckViewModel GetCheckViewModel() {
        string path = Path.Combine(_revitRepository.GetObjectName(), _revitRepository.GetDocumentName());
        var checks = ChecksConfig.GetChecksConfig(path, _revitRepository.Doc);

        return checks.Checks
            .Select(c => new CheckViewModel(_revitRepository,
            _localization,
            OpenFileDialogService,
            SaveFileDialogService,
            MessageBoxService,
            _settingsConfig,
            _filterContextsProvider,
            _contentDialogService,
            c,
            _session))
            .FirstOrDefault(c => c.ReportName.Equals(Name));
    }

    private void FindImaginaryClashes() {
        if(_imaginaryFirstClashes is null || _imaginarySecondClashes is null) {
            var checkViewModel = GetCheckViewModel();
            if(checkViewModel is not null) {
                (var firstProviders, var secondProviders) = checkViewModel.GetProviders();
                _imaginaryFirstClashes = FilterElements(Clashes, GetElementViewModels(firstProviders))
                    .Select(e => new ImaginaryFirstClashViewModel(_revitRepository, e, _localization))
                    .ToArray();
                _imaginarySecondClashes = FilterElements(Clashes, GetElementViewModels(secondProviders))
                    .Select(e => new ImaginarySecondClashViewModel(_revitRepository, e, _localization))
                    .ToArray();
                SetAdditionalParamValues(_imaginaryFirstClashes);
                SetAdditionalParamValues(_imaginarySecondClashes);
            } else {
                _imaginaryFirstClashes = [];
                _imaginarySecondClashes = [];
            }
        }
    }

    /// <summary>
    /// Находит элементы, которые не участвуют в коллизиях
    /// </summary>
    /// <param name="clashes">Коллизии</param>
    /// <param name="elementsToFilter">Элементы для проверки</param>
    /// <returns>Элементы из заданной коллекции, которые не участвуют в заданных коллизиях</returns>
    private ICollection<ElementViewModel> FilterElements(
        ICollection<ClashViewModel> clashes,
        ICollection<ElementViewModel> elementsToFilter) {

        var clashElements = clashes.SelectMany(c => new[] { c.Clash.MainElement, c.Clash.OtherElement })
            .ToHashSet();

        return [.. elementsToFilter.Where(e => !clashElements.Contains(e.Element))];
    }

    private ICollection<ElementViewModel> GetElementViewModels(ICollection<IProvider> providers) {
        return [.. providers.SelectMany(GetElementViewModels)];
    }

    private ICollection<ElementViewModel> GetElementViewModels(IProvider provider) {
        return [.. provider.GetElements()
            .Select(e => new ElementViewModel(
                new ElementModel(e, provider.MainTransform),
                _revitRepository.ConvertToM3(e.GetSolids().Sum(s => s.GetVolumeOrDefault(0) ?? 0))))];
    }

    private void OnClashChanged(object sender, EventArgs e) {
        HasUnsavedChanges = true;
        ClashesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SelectClashes(IList clashes) {
        SelectedGuiClashes = new ObservableCollection<IClashViewModel>(
            clashes?.OfType<IClashViewModel>() ?? []);
    }

    // мультиредактирование только для статуса коллизии
    private void OnGuiClashPropertyChanged(object sender, PropertyChangedEventArgs e) {
        if(_isApplyingStatus
            || e.PropertyName != nameof(IClashViewModel.ClashStatus)
            || sender is not IClashViewModel changed
            || !SelectedGuiClashes.Contains(changed)) {
            return;
        }

        try {
            _isApplyingStatus = true;
            foreach(var clash in SelectedGuiClashes.Where(c => !ReferenceEquals(c, changed)).ToArray()) {
                clash.ClashStatus = changed.ClashStatus;
            }
        } finally {
            _isApplyingStatus = false;
        }
    }

    private async Task PickElementsAsync(
        IList rows, Func<IClashViewModel, IEnumerable<ElementModel>> getElements) {
        List<ElementModel> elements = [];
        foreach(var clash in rows.OfType<IClashViewModel>().ToArray()) {
            try {
                elements.AddRange(getElements(clash));
            } catch(NotSupportedException) {
                continue;
            }
        }
        if(elements.Count == 0) {
            return;
        }

        await _operations.RunAsync(() => {
            _revitRepository.SelectElements(elements);
            return true;
        }, CancellationToken.None);
    }

    private bool CanPickElements(IList rows) {
        return rows?.Count > 0;
    }
}

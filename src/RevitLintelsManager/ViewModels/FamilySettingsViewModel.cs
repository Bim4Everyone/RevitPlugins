using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;
using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;

using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Models.Settings;
using RevitLintelsManager.Services.Settings;

namespace RevitLintelsManager.ViewModels;

internal class FamilySettingsViewModel : BaseViewModel {
    private readonly ISettingsCatalog _catalog;
    private readonly Dictionary<string, LintelFamilySettings> _familySettings = [];
    private readonly ObservableCollection<FamilyViewModel> _lintelFamilyViewModels;
    private readonly ILocalizationService _localizationService;
    private readonly ObservableCollection<FamilyViewModel> _openingFamilyViewModels;
    private readonly ObservableCollection<FamilyViewModel> _selectedOpeningFamilyViewModels;
    private readonly PluginConfig.SystemPluginConfig _systemPluginConfig;
    private ObservableCollection<FamilyViewModel> _filteredLintelFamilies;
    private ObservableCollection<FamilyViewModel> _filteredOpeningFamilies;
    private ObservableCollection<ParamViewModel> _lintelParametersDouble;
    private ObservableCollection<ParamViewModel> _lintelParametersInteger;
    private string _lintelSearchText;
    private string _openingSearchText;
    private FamilyViewModel _selectedLintelFamilyViewModel;
    private ParamViewModel _selectedLintelLeftCornerParam;
    private ParamViewModel _selectedLintelLeftOffsetParam;
    private ParamViewModel _selectedLintelLeftWeldingParam;
    private ParamViewModel _selectedLintelRightCornerParam;
    private ParamViewModel _selectedLintelRightOffsetParam;
    private ParamViewModel _selectedLintelRightWeldingParam;
    private ParamViewModel _selectedLintelThicknessParam;
    private ParamViewModel _selectedLintelWidthParam;

    /// <summary>Восстанавливает выбор семейств и параметров из каталога текущего проекта.</summary>
    public FamilySettingsViewModel(
        ISettingsCatalog catalog,
        PluginConfig.SystemPluginConfig systemPluginConfig,
        ILocalizationService localizationService,
        LintelManagerSettings settings,
        ISettingsCommandFactory commandFactory) {
        _catalog = catalog;
        _systemPluginConfig = systemPluginConfig;
        _localizationService = localizationService;
        SelectLintelFamilyCommand =
            commandFactory.Create<FamilyViewModel>(family => SelectedLintelFamilyViewModel = family);
        SearchLintelFamiliesCommand = commandFactory.Create(ApplySearchLintelFamilies);
        SearchOpeningFamiliesCommand = commandFactory.Create(ApplySearchOpeningFamilies);
        _lintelFamilyViewModels = new ObservableCollection<FamilyViewModel>(
            _catalog.LintelFamilies
                .OrderBy(family => family.Family.Name)
                .Select(CreateFamilyViewModel));
        if(settings.LintelFamilySettings?.LintelFamily is not null) {
            _familySettings[settings.LintelFamilySettings.LintelFamily] = settings.LintelFamilySettings;
        }

        SelectedLintelFamilyViewModel = _lintelFamilyViewModels
            .FirstOrDefault(family => family.Name == settings.LintelFamilySettings?.LintelFamily);
        if(SelectedLintelFamilyViewModel is null) {
            UpdateLintelParameters();
        }

        var selectedNames = (settings.OpeningFamilySettings?.FamilyNames ?? [])
            .ToHashSet();
        _openingFamilyViewModels = new ObservableCollection<FamilyViewModel>(
            _catalog.OpeningFamilies
                .Select(CreateFamilyViewModel)
                .OrderByDescending(family => selectedNames.Contains(family.Name))
                .ThenBy(family => family.Name));
        _selectedOpeningFamilyViewModels = [];
        foreach(var family in _openingFamilyViewModels) {
            family.IsChecked = selectedNames.Contains(family.Name);
            if(family.IsChecked) {
                _selectedOpeningFamilyViewModels.Add(family);
            }

            family.PropertyChanged += OnOpeningFamilyChanged;
        }

        ApplySearchLintelFamilies();
        ApplySearchOpeningFamilies();
    }

    public ICommand SearchLintelFamiliesCommand { get; }
    public ICommand SearchOpeningFamiliesCommand { get; }

    public ObservableCollection<FamilyViewModel> FilteredLintelFamilies {
        get => _filteredLintelFamilies;
        private set => RaiseAndSetIfChanged(ref _filteredLintelFamilies, value);
    }

    public ObservableCollection<FamilyViewModel> FilteredOpeningFamilies {
        get => _filteredOpeningFamilies;
        private set => RaiseAndSetIfChanged(ref _filteredOpeningFamilies, value);
    }

    public ICommand SelectLintelFamilyCommand { get; }

    public string LintelSearchText {
        get => _lintelSearchText;
        set => RaiseAndSetIfChanged(ref _lintelSearchText, value);
    }

    public string OpeningSearchText {
        get => _openingSearchText;
        set => RaiseAndSetIfChanged(ref _openingSearchText, value);
    }

    public FamilyViewModel SelectedLintelFamilyViewModel {
        get => _selectedLintelFamilyViewModel;
        set {
            if(_selectedLintelFamilyViewModel == value) {
                return;
            }

            if(_selectedLintelFamilyViewModel is not null) {
                _familySettings[_selectedLintelFamilyViewModel.Name] = GetLintelSettings();
            }

            RaiseAndSetIfChanged(ref _selectedLintelFamilyViewModel, value);
            foreach(var family in _lintelFamilyViewModels) {
                family.IsChecked = family == value;
            }

            UpdateLintelParameters();
            SelectionChanged?.Invoke();
        }
    }

    public ObservableCollection<ParamViewModel> LintelParametersDouble {
        get => _lintelParametersDouble;
        set => RaiseAndSetIfChanged(ref _lintelParametersDouble, value);
    }

    public ObservableCollection<ParamViewModel> LintelParametersInteger {
        get => _lintelParametersInteger;
        set => RaiseAndSetIfChanged(ref _lintelParametersInteger, value);
    }

    public ParamViewModel SelectedLintelWidthParam {
        get => _selectedLintelWidthParam;
        set => RaiseAndSetIfChanged(ref _selectedLintelWidthParam, value);
    }

    public ParamViewModel SelectedLintelThicknessParam {
        get => _selectedLintelThicknessParam;
        set => RaiseAndSetIfChanged(ref _selectedLintelThicknessParam, value);
    }

    public ParamViewModel SelectedLintelRightOffsetParam {
        get => _selectedLintelRightOffsetParam;
        set => RaiseAndSetIfChanged(ref _selectedLintelRightOffsetParam, value);
    }

    public ParamViewModel SelectedLintelLeftOffsetParam {
        get => _selectedLintelLeftOffsetParam;
        set => RaiseAndSetIfChanged(ref _selectedLintelLeftOffsetParam, value);
    }

    public ParamViewModel SelectedLintelRightCornerParam {
        get => _selectedLintelRightCornerParam;
        set => RaiseAndSetIfChanged(ref _selectedLintelRightCornerParam, value);
    }

    public ParamViewModel SelectedLintelLeftCornerParam {
        get => _selectedLintelLeftCornerParam;
        set => RaiseAndSetIfChanged(ref _selectedLintelLeftCornerParam, value);
    }

    public ParamViewModel SelectedLintelRightWeldingParam {
        get => _selectedLintelRightWeldingParam;
        set => RaiseAndSetIfChanged(ref _selectedLintelRightWeldingParam, value);
    }

    public ParamViewModel SelectedLintelLeftWeldingParam {
        get => _selectedLintelLeftWeldingParam;
        set => RaiseAndSetIfChanged(ref _selectedLintelLeftWeldingParam, value);
    }

    public string LintelFamiliesHint =>
        _localizationService.GetLocalizedString(
            "FamilySettingsPage.LintelFamiliesHint",
            string.Join(
                ", ",
                _systemPluginConfig.DefaultLintelCats
                    .Select(category => LabelUtils.GetLabelFor(category))));

    public string OpeningFamiliesHint =>
        _localizationService.GetLocalizedString(
            "FamilySettingsPage.OpeningFamiliesHint",
            PluginConfig.SystemPluginConfig.OpeningWidthParamName);

    public event Action SelectionChanged;

    /// <summary>Возвращает семейства для поиска общего параметра фиксации.</summary>
    public IEnumerable<RevitFamily> GetSelectedFamilies() {
        var lintelFamily = _catalog.LintelFamilies
            .FirstOrDefault(family => family.Family == SelectedLintelFamilyViewModel?.Family);
        if(lintelFamily is null) {
            return [];
        }

        var names = _selectedOpeningFamilyViewModels
            .Select(family => family.Name)
            .ToHashSet();
        return new[] { lintelFamily }
            .Concat(
                _catalog.OpeningFamilies
                    .Where(family => names.Contains(family.Family.Name)));
    }

    /// <summary>Собирает выбранное семейство и восемь сопоставленных ролей параметров.</summary>
    public LintelFamilySettings GetLintelSettings() {
        return new LintelFamilySettings(
            SelectedLintelFamilyViewModel?.Name,
            SelectedLintelWidthParam?.RevitParam?.Name,
            SelectedLintelThicknessParam?.RevitParam?.Name,
            SelectedLintelRightOffsetParam?.RevitParam?.Name,
            SelectedLintelLeftOffsetParam?.RevitParam?.Name,
            SelectedLintelRightCornerParam?.RevitParam?.Name,
            SelectedLintelLeftCornerParam?.RevitParam?.Name,
            SelectedLintelRightWeldingParam?.RevitParam?.Name,
            SelectedLintelLeftWeldingParam?.RevitParam?.Name);
    }

    /// <summary>Собирает имена отмеченных семейств проёмов для сохранения.</summary>
    public OpeningFamilySettings GetOpeningSettings() {
        return new OpeningFamilySettings(
            _selectedOpeningFamilyViewModels
                .Select(family => family.Name)
                .ToArray());
    }

    /// <summary>Возвращает первую ошибку выбора семейств или сопоставления параметров.</summary>
    public string GetErrorText() {
        if(SelectedLintelFamilyViewModel?.Family is null) {
            return _localizationService.GetLocalizedString("Validation.SelectLintelFamily");
        }

        if(_selectedOpeningFamilyViewModels.Count == 0) {
            return _localizationService.GetLocalizedString("Validation.SelectOpeningFamilies");
        }

        var parameters = new[] {
            SelectedLintelWidthParam,
            SelectedLintelThicknessParam,
            SelectedLintelRightOffsetParam,
            SelectedLintelLeftOffsetParam,
            SelectedLintelRightCornerParam,
            SelectedLintelLeftCornerParam,
            SelectedLintelRightWeldingParam,
            SelectedLintelLeftWeldingParam
        };
        return parameters
            .Any(parameter => parameter?.RevitParam is null)
            ? _localizationService.GetLocalizedString("Validation.SelectFamilyParameters")
            : null;
    }

    // Сохраняет отображаемое имя категории семейства из каталога Revit.
    private static FamilyViewModel CreateFamilyViewModel(RevitFamily family) {
        return new FamilyViewModel(
            family.Family.Name,
            family.Family.FamilyCategory?.Name
            ?? family.FamilySymbols?
                .FirstOrDefault()
                ?.Category?.Name,
            family);
    }

    // Фильтрует доступные семейства перемычек по тексту поиска.
    private void ApplySearchLintelFamilies() {
        FilteredLintelFamilies = new ObservableCollection<FamilyViewModel>(
            string.IsNullOrEmpty(LintelSearchText)
                ? _lintelFamilyViewModels
                : _lintelFamilyViewModels
                    .Where(family =>
                        family.Name.IndexOf(LintelSearchText, StringComparison.OrdinalIgnoreCase) >= 0));
    }

    // Фильтрует список проёмов с сохранением отметок скрытых семейств.
    private void ApplySearchOpeningFamilies() {
        FilteredOpeningFamilies = new ObservableCollection<FamilyViewModel>(
            string.IsNullOrEmpty(OpeningSearchText)
                ? _openingFamilyViewModels
                : _openingFamilyViewModels
                    .Where(family =>
                        family.Name.IndexOf(OpeningSearchText, StringComparison.OrdinalIgnoreCase) >= 0));
    }

    // Создаёт варианты выбора параметра вместе с пустой позицией списка.
    private ObservableCollection<ParamViewModel> CreateParameters(IEnumerable<RevitParam> parameters) {
        return new ObservableCollection<ParamViewModel>(
            new[] {
                    new ParamViewModel(_localizationService.GetLocalizedString("FamilySettingsViewModel.ParamNoSelect"))
                }
                .Concat(
                    parameters
                        .Distinct()
                        .OrderBy(param => param.Name)
                        .Select(param => new ParamViewModel(param.Name, param))));
    }

    // Восстанавливает выбор по имени либо возвращает пустую позицию.
    private static ParamViewModel SelectParameter(IEnumerable<ParamViewModel> parameters, string name) {
        return parameters
                   .FirstOrDefault(parameter => parameter.RevitParam?.Name == name)
               ?? parameters
                   .First();
    }

    // Обновляет допустимые варианты всех восьми ролей для выбранного семейства.
    private void UpdateLintelParameters() {
        var parameters = SelectedLintelFamilyViewModel?.OrderedParams?
                             .ToArray()
                         ?? [];
        LintelParametersDouble = CreateParameters(
            parameters
                .Where(param => param.StorageType == StorageType.Double));
        LintelParametersInteger = CreateParameters(
            parameters
                .Where(param => param.StorageType == StorageType.Integer));
        _familySettings.TryGetValue(SelectedLintelFamilyViewModel?.Name ?? string.Empty, out var settings);
        settings ??= new LintelFamilySettings(
            null,
            PluginConfig.SystemPluginConfig.LintelWidthParamName,
            PluginConfig.SystemPluginConfig.LintelThicknessParamName,
            PluginConfig.SystemPluginConfig.LintelRightOffsetParamName,
            PluginConfig.SystemPluginConfig.LintelLeftOffsetParamName,
            PluginConfig.SystemPluginConfig.LintelRightCornerParamName,
            PluginConfig.SystemPluginConfig.LintelLeftCornerParamName,
            PluginConfig.SystemPluginConfig.LintelRightWeldingParamName,
            PluginConfig.SystemPluginConfig.LintelLeftWeldingParamName);
        SelectedLintelWidthParam = SelectParameter(LintelParametersDouble, settings.LintelWidth);
        SelectedLintelThicknessParam = SelectParameter(LintelParametersDouble, settings.LintelThickness);
        SelectedLintelRightOffsetParam = SelectParameter(LintelParametersDouble, settings.LintelRightOffset);
        SelectedLintelLeftOffsetParam = SelectParameter(LintelParametersDouble, settings.LintelLeftOffset);
        SelectedLintelRightCornerParam = SelectParameter(LintelParametersInteger, settings.LintelRightCorner);
        SelectedLintelLeftCornerParam = SelectParameter(LintelParametersInteger, settings.LintelLeftCorner);
        SelectedLintelRightWeldingParam = SelectParameter(LintelParametersInteger, settings.LintelRightWelding);
        SelectedLintelLeftWeldingParam = SelectParameter(LintelParametersInteger, settings.LintelLeftWelding);
    }

    // Синхронизирует отмеченные семейства и пересчитывает зависимый выбор.
    private void OnOpeningFamilyChanged(object sender, PropertyChangedEventArgs e) {
        if(e.PropertyName != nameof(FamilyViewModel.IsChecked)
           || sender is not FamilyViewModel family) {
            return;
        }

        if(family.IsChecked) {
            _selectedOpeningFamilyViewModels.Add(family);
        } else {
            _selectedOpeningFamilyViewModels.Remove(family);
        }

        SelectionChanged?.Invoke();
    }
}

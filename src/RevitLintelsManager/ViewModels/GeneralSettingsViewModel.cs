using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;

using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;

using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Models.Settings;
using RevitLintelsManager.Services.Configuration;
using RevitLintelsManager.Services.Revit;
using RevitLintelsManager.Services.Settings;

namespace RevitLintelsManager.ViewModels;

internal class GeneralSettingsViewModel : BaseViewModel {
    private readonly FamilySettingsViewModel _familySettings;

    private readonly ILocalizationService _localizationService;
    private readonly IParamService _paramService;
    private string _fixParameterName;
    private ObservableCollection<ParamViewModel> _fixParameters;
    private string _matchAlignmentText;
    private string _matchSearchText;
    private string _maximumCornerDistanceText;
    private string _minimalBearingText;
    private string _minimalHeightText;
    private ParamViewModel _selectedFixParameter;
    private ItemViewModel _selectedPhase;

    /// <summary>Загружает общие настройки и оба перечня типов для исходного проекта.</summary>
    public GeneralSettingsViewModel(
        ISettingsCatalog repository,
        IParamService paramService,
        ILocalizationService localizationService,
        FamilySettingsViewModel familySettings,
        LintelManagerSettings settings,
        PluginConfig.SystemPluginConfig systemConfig) {
        _localizationService = localizationService;
        _paramService = paramService;
        _familySettings = familySettings;
        _fixParameterName = settings.LintelFixParamName;
        Phases = new ObservableCollection<ItemViewModel>(
            repository.PhaseNames
                .Select(name => new ItemViewModel(name)));
        SelectedPhase = Phases
                            .FirstOrDefault(phase => phase.Name == settings.PhaseName)
                        ?? Phases
                            .LastOrDefault();
        MinimalHeightText = settings.MinimalHeightAboveOpeningMm.ToString(CultureInfo.CurrentCulture);
        double minimalBearing = settings.MinimalBearingMm ?? PluginConfig.SystemPluginConfig.DefaultMinimalBearingMm;
        _minimalBearingText = minimalBearing.ToString("R", CultureInfo.CurrentCulture);
        double cornerDistance = settings.MaximumCornerDistanceMm
                                ?? PluginConfig.SystemPluginConfig.DefaultMaximumCornerDistanceMm;
        _maximumCornerDistanceText = cornerDistance.ToString("R", CultureInfo.CurrentCulture);
        _matchAlignmentText = settings.MatchAlignmentMm.ToString("R", CultureInfo.CurrentCulture);
        _matchSearchText = settings.MatchSearchMm.ToString("R", CultureInfo.CurrentCulture);
        var catalog = repository.GetStructureTypes()
            .ToLookup(type => type.Settings.GetKey());
        ReinforcedConcreteTypes = new StructureTypeListViewModel(
            settings.GetReinforcedConcreteTypes(),
            systemConfig.ReinforcedConcreteCategories,
            catalog,
            localizationService);
        SteelTypes = new StructureTypeListViewModel(
            settings.SteelTypes ?? [],
            systemConfig.SteelCategories,
            catalog,
            localizationService);
        SteelTypes.ExcludeTypes(ReinforcedConcreteTypes.GetSelectedTypes());
        ReinforcedConcreteTypes.ExcludeTypes(SteelTypes.GetSelectedTypes());
        ReinforcedConcreteTypes.SelectionChanged += OnConcreteTypeChanged;
        SteelTypes.SelectionChanged += _ => ReinforcedConcreteTypes.ExcludeTypes(SteelTypes.GetSelectedTypes());
        RefreshFixParameters();
        _familySettings.SelectionChanged += RefreshFixParameters;
    }

    public ObservableCollection<ItemViewModel> Phases { get; }
    public StructureTypeListViewModel ReinforcedConcreteTypes { get; }
    public StructureTypeListViewModel SteelTypes { get; }

    public ObservableCollection<ParamViewModel> FixParameters {
        get => _fixParameters;
        private set => RaiseAndSetIfChanged(ref _fixParameters, value);
    }

    public ParamViewModel SelectedFixParameter {
        get => _selectedFixParameter;
        set {
            RaiseAndSetIfChanged(ref _selectedFixParameter, value);
            if(value?.RevitParam is not null) {
                _fixParameterName = value.RevitParam.Name;
            }
        }
    }

    public ItemViewModel SelectedPhase {
        get => _selectedPhase;
        set => RaiseAndSetIfChanged(ref _selectedPhase, value);
    }

    public string MinimalHeightText {
        get => _minimalHeightText;
        set => RaiseAndSetIfChanged(ref _minimalHeightText, value);
    }

    public string MatchAlignmentText {
        get => _matchAlignmentText;
        set {
            RaiseAndSetIfChanged(ref _matchAlignmentText, value);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public string MatchSearchText {
        get => _matchSearchText;
        set {
            RaiseAndSetIfChanged(ref _matchSearchText, value);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public string MinimalBearingText {
        get => _minimalBearingText;
        set {
            if(_minimalBearingText == value) {
                return;
            }

            RaiseAndSetIfChanged(ref _minimalBearingText, value);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public string MaximumCornerDistanceText {
        get => _maximumCornerDistanceText;
        set {
            RaiseAndSetIfChanged(ref _maximumCornerDistanceText, value);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public event Action<string> StructureWallSelectionChanged;

    /// <summary>Возвращает имена разрешённых ЖБ стен для редактора назначений.</summary>
    public IEnumerable<string> GetStructureWallNames() {
        return ReinforcedConcreteTypes.GetSelectedTypes()
            .Where(type => type.Settings.IsWallType())
            .Select(type => type.Settings.TypeName);
    }

    /// <summary>Возвращает проверенное значение высоты кладки в миллиметрах.</summary>
    public double GetMinimalHeight() {
        return double.Parse(MinimalHeightText, NumberStyles.Float, CultureInfo.CurrentCulture);
    }

    /// <summary>Подготавливает копию общих настроек с обоими перечнями для сохранения.</summary>
    public LintelManagerSettings BuildSettings(LintelManagerSettings source) {
        double bearing = double.Parse(MinimalBearingText, NumberStyles.Float, CultureInfo.CurrentCulture);
        double cornerDistance = double.Parse(
            MaximumCornerDistanceText,
            NumberStyles.Float,
            CultureInfo.CurrentCulture);
        var updated = source.WithGeneralSettings(
            bearing,
            cornerDistance,
            ReinforcedConcreteTypes.GetSelectedTypes()
                .Select(type => type.Settings),
            SteelTypes.GetSelectedTypes()
                .Select(type => type.Settings));
        var limits = ReadMatchLimits();
        updated.MatchAlignmentMm = limits.AlignmentMm;
        updated.MatchSearchMm = limits.SearchMm;
        return updated;
    }

    /// <summary>Возвращает первую ошибку общих настроек для окна и команды сохранения.</summary>
    public string GetErrorText() {
        if(!ParamService.IsYesNo(SelectedFixParameter?.RevitParam)) {
            return _localizationService.GetLocalizedString("Validation.SelectFixParameter");
        }

        if(SelectedPhase is null) {
            return _localizationService.GetLocalizedString("Validation.SelectPhase");
        }

        if(!double.TryParse(MinimalHeightText, NumberStyles.Float, CultureInfo.CurrentCulture, out double height)
           || double.IsNaN(height)
           || double.IsInfinity(height)
           || height < 0) {
            return _localizationService.GetLocalizedString("Validation.MinimalHeight");
        }

        return GetBearingError(MinimalBearingText, "Validation.MinimalBearing")
               ?? GetBearingError(MaximumCornerDistanceText, "Manager.Validation.MaximumCornerDistance")
               ?? (ReadMatchLimits()?.IsValid == true
                   ? null
                   : _localizationService.GetLocalizedString("Validation.MatchLimits"));
    }

    // Проверяет введённую длину опирания в культуре редактора.
    private string GetBearingError(string text, string errorKey) {
        return double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value)
               && LintelManagerConfigValidator.IsValidMinimalBearing(value)
            ? null
            : _localizationService.GetLocalizedString(errorKey);
    }

    // Читает миллиметры в культуре редактора; неполный ввод блокирует сохранение.
    private MatchLimits ReadMatchLimits() {
        return double.TryParse(MatchAlignmentText, NumberStyles.Float, CultureInfo.CurrentCulture, out double alignment)
               && double.TryParse(MatchSearchText, NumberStyles.Float, CultureInfo.CurrentCulture, out double search)
            ? new MatchLimits(alignment, search)
            : null;
    }

    // Подбирает параметры фиксации, общие для выбранных семейств.
    private void RefreshFixParameters() {
        FixParameters = new ObservableCollection<ParamViewModel>(
            new[] {
                    new ParamViewModel(_localizationService.GetLocalizedString("FamilySettingsViewModel.ParamNoSelect"))
                }
                .Concat(
                    _paramService.GetCommonFixParams(_familySettings.GetSelectedFamilies())
                        .Select(param => new ParamViewModel(param.Name, param))));
        SelectedFixParameter = FixParameters
                                   .FirstOrDefault(param => param.RevitParam?.Name == _fixParameterName)
                               ?? FixParameters
                                   .First();
    }

    // Скрывает выбранные ЖБ типы в металле и обновляет назначения стен.
    private void OnConcreteTypeChanged(StructureTypeViewModel type) {
        SteelTypes.ExcludeTypes(ReinforcedConcreteTypes.GetSelectedTypes());
        if(type.Selection.Settings.IsWallType()) {
            StructureWallSelectionChanged?.Invoke(
                type.IsChecked
                    ? type.Selection.Settings.TypeName
                    : null);
            CommandManager.InvalidateRequerySuggested();
        }
    }
}

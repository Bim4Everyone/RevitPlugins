using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Input;

using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitDocumenter.Models;
using RevitDocumenter.Models.RoomDimensions;
using RevitDocumenter.Models.RoomDimensions.Settings;

namespace RevitDocumenter.ViewModels;

/// <summary>
/// ViewModel окна образмеривания помещений.
/// </summary>
internal class RoomDimensioningViewModel : BaseViewModel {
    private readonly PluginConfig _pluginConfig;
    private readonly RevitRepository _revitRepository;
    private readonly ILocalizationService _localizationService;
    private readonly RoomDimensioningSettingsReader _settingsReader;
    private readonly RoomDimensioningService _dimensioningService;

    private RoomDimensioningSettings _settings;
    private string _settingsPath;
    private string _settingsErrorText;
    private string _activeViewName;
    private List<RoomTypeSummaryViewModel> _roomTypeSummaries = [];
    private int _totalRoomCount;
    private int _unmatchedRoomCount;
    private string _errorText;
    private bool _debugMode;
    private bool _dimensionWindows;
    private bool _dimensionDoors;
    private bool _allowDimensionsInOpenings;
    private bool _dimensionWallThickness;
    private bool _skipOverallForShortChains;
    private string _shortChainMaxSegmentsText;
    private bool _ignoreRoomSeparationLines;
    private bool _ignoreBeaconPartitions;
    private string _beaconPartitionText;
    private bool _isSettingsLoaded;

    public RoomDimensioningViewModel(
        PluginConfig pluginConfig,
        RevitRepository revitRepository,
        ILocalizationService localizationService,
        RoomDimensioningSettingsReader settingsReader,
        RoomDimensioningService dimensioningService,
        IOpenFileDialogService openFileDialogService) {
        _pluginConfig = pluginConfig.ThrowIfNull();
        _revitRepository = revitRepository.ThrowIfNull();
        _localizationService = localizationService.ThrowIfNull();
        _settingsReader = settingsReader.ThrowIfNull();
        _dimensioningService = dimensioningService.ThrowIfNull();
        OpenFileDialogService = openFileDialogService.ThrowIfNull();

        LoadViewCommand = RelayCommand.Create(LoadView);
        BrowseSettingsCommand = RelayCommand.Create(BrowseSettings);
        AcceptViewCommand = RelayCommand.Create(AcceptView, CanAcceptView);
    }

    public ICommand LoadViewCommand { get; }
    public ICommand BrowseSettingsCommand { get; }
    public ICommand AcceptViewCommand { get; }

    public IOpenFileDialogService OpenFileDialogService { get; }

    /// <summary>
    /// Путь к JSON-файлу настроек.
    /// </summary>
    public string SettingsPath {
        get => _settingsPath;
        set => RaiseAndSetIfChanged(ref _settingsPath, value);
    }

    /// <summary>
    /// Ошибка чтения файла настроек.
    /// </summary>
    public string SettingsErrorText {
        get => _settingsErrorText;
        set => RaiseAndSetIfChanged(ref _settingsErrorText, value);
    }

    public string ActiveViewName {
        get => _activeViewName;
        set => RaiseAndSetIfChanged(ref _activeViewName, value);
    }

    /// <summary>
    /// Сводка по типам помещений из настроек.
    /// </summary>
    public List<RoomTypeSummaryViewModel> RoomTypeSummaries {
        get => _roomTypeSummaries;
        set => RaiseAndSetIfChanged(ref _roomTypeSummaries, value);
    }

    /// <summary>
    /// Количество размещенных помещений на активном виде.
    /// </summary>
    public int TotalRoomCount {
        get => _totalRoomCount;
        set => RaiseAndSetIfChanged(ref _totalRoomCount, value);
    }

    /// <summary>
    /// Количество помещений, тип которых не найден в настройках. Они будут пропущены.
    /// </summary>
    public int UnmatchedRoomCount {
        get => _unmatchedRoomCount;
        set => RaiseAndSetIfChanged(ref _unmatchedRoomCount, value);
    }

    /// <summary>
    /// Режим отладки: контур в Revit, журнал и изображение вида. Сохраняется в файл настроек (Debug.Enabled).
    /// </summary>
    public bool DebugMode {
        get => _debugMode;
        set => RaiseAndSetIfChanged(ref _debugMode, value);
    }

    /// <summary>
    /// Объединять расчётные области через разделители помещений.
    /// </summary>
    public bool IgnoreRoomSeparationLines {
        get => _ignoreRoomSeparationLines;
        set => RaiseAndSetIfChanged(ref _ignoreRoomSeparationLines, value);
    }

    public bool DimensionWindows {
        get => _dimensionWindows;
        set => RaiseAndSetIfChanged(ref _dimensionWindows, value);
    }

    public bool DimensionDoors {
        get => _dimensionDoors;
        set => RaiseAndSetIfChanged(ref _dimensionDoors, value);
    }

    public bool AllowDimensionsInOpenings {
        get => _allowDimensionsInOpenings;
        set => RaiseAndSetIfChanged(ref _allowDimensionsInOpenings, value);
    }

    public bool DimensionWallThickness {
        get => _dimensionWallThickness;
        set => RaiseAndSetIfChanged(ref _dimensionWallThickness, value);
    }

    public bool SkipOverallForShortChains {
        get => _skipOverallForShortChains;
        set {
            RaiseAndSetIfChanged(ref _skipOverallForShortChains, value);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public string ShortChainMaxSegmentsText {
        get => _shortChainMaxSegmentsText;
        set {
            RaiseAndSetIfChanged(ref _shortChainMaxSegmentsText, value);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>
    /// Исключать маячковые перегородки по назначению экземпляра стены.
    /// </summary>
    public bool IgnoreBeaconPartitions {
        get => _ignoreBeaconPartitions;
        set => RaiseAndSetIfChanged(ref _ignoreBeaconPartitions, value);
    }

    /// <summary>
    /// Искомый текст в назначении экземпляра маячковой стены.
    /// </summary>
    public string BeaconPartitionText {
        get => _beaconPartitionText;
        set => RaiseAndSetIfChanged(ref _beaconPartitionText, value);
    }

    /// <summary>
    /// Файл настроек прочитан без ошибок.
    /// </summary>
    public bool IsSettingsLoaded {
        get => _isSettingsLoaded;
        set => RaiseAndSetIfChanged(ref _isSettingsLoaded, value);
    }

    /// <summary>
    /// Текст ошибки, из-за которой запуск недоступен.
    /// </summary>
    public string ErrorText {
        get => _errorText;
        set => RaiseAndSetIfChanged(ref _errorText, value);
    }

    private void LoadView() {
        ActiveViewName = _revitRepository.ActiveView.Name;

        string path = _pluginConfig.GetSettings(_revitRepository.Document)?.RoomDimensioningSettingsPath;
        // Если файл еще не выбран или пропал по сохраненному пути, сразу предлагаем выбрать
        if(string.IsNullOrWhiteSpace(path) || !File.Exists(path)) {
            if(OpenFileDialogService.ShowDialog()) {
                path = OpenFileDialogService.File.FullName;
            }
        }
        LoadSettings(path);
    }

    private void BrowseSettings() {
        if(OpenFileDialogService.ShowDialog()) {
            LoadSettings(OpenFileDialogService.File.FullName);
        }
    }

    private void LoadSettings(string path) {
        SettingsPath = path;
        _settings = null;
        IsSettingsLoaded = false;
        RoomTypeSummaries = [];
        TotalRoomCount = 0;
        UnmatchedRoomCount = 0;

        if(string.IsNullOrWhiteSpace(path)) {
            SettingsErrorText = Localize("RoomDimensioningWindow.SettingsFileNotSelected");
            return;
        }

        try {
            _settings = _settingsReader.Read(path);
            SettingsErrorText = string.Empty;
            DebugMode = _settings.Debug.Enabled;
            DimensionWindows = _settings.Layout.DimensionWindows;
            DimensionDoors = _settings.Layout.DimensionDoors;
            AllowDimensionsInOpenings = _settings.Layout.AllowDimensionsInOpenings;
            DimensionWallThickness = _settings.Layout.DimensionWallThickness;
            SkipOverallForShortChains = _settings.Layout.SkipOverallForShortChains;
            ShortChainMaxSegmentsText = _settings.Layout.ShortChainMaxSegments.ToString(CultureInfo.InvariantCulture);
            IgnoreRoomSeparationLines = _settings.Areas.IgnoreRoomSeparationLines;
            IgnoreBeaconPartitions = _settings.Areas.IgnoreBeaconPartitions;
            BeaconPartitionText = _settings.Areas.BeaconPartitionText;
            IsSettingsLoaded = true;
        } catch(InvalidOperationException ex) {
            SettingsErrorText = ex.Message;
            return;
        }

        BuildSummary();
    }

    private void BuildSummary() {
        var rooms = _revitRepository.GetRoomsOnActiveView();
        var dimensionTypeNames = new HashSet<string>(_revitRepository.DimensionTypes.Select(d => d.Name));

        var roomCountByType = new Dictionary<RoomTypeSettings, int>();
        int unmatchedCount = 0;
        foreach(var room in rooms) {
            var roomType = RoomTypeMatcher.Match(room, _settings);
            if(roomType is null) {
                unmatchedCount++;
                continue;
            }
            roomCountByType.TryGetValue(roomType, out int count);
            roomCountByType[roomType] = count + 1;
        }

        RoomTypeSummaries = _settings.RoomTypes
            .Select(t => new RoomTypeSummaryViewModel(
                t.Name,
                t.PurposeValue,
                roomCountByType.TryGetValue(t, out int count) ? count : 0,
                t.DimensionTypeName,
                dimensionTypeNames.Contains(t.DimensionTypeName)))
            .ToList();
        TotalRoomCount = rooms.Count;
        UnmatchedRoomCount = unmatchedCount;
    }

    private void AcceptView() {
        SaveConfig();
        string settingsSaveError = SaveRunOptions();
        var result = _dimensioningService.Run(_settings, SettingsPath);

        string message = BuildResultMessage(result);
        if(settingsSaveError != null) {
            message += Environment.NewLine + settingsSaveError;
        }
        TaskDialog.Show(Localize("RoomDimensioningWindow.Title"), message);
    }

    /// <summary>
    /// Записывает параметры запуска в файл настроек.
    /// </summary>
    /// <returns>Текст ошибки записи или null.</returns>
    private string SaveRunOptions() {
        string beaconText = AreaSettings.NormalizeBeaconPartitionText(BeaconPartitionText);
        int shortChainMaxSegments = TryGetShortChainMaxSegments(out int count)
            ? count : _settings.Layout.ShortChainMaxSegments;
        if(_settings.Debug.Enabled == DebugMode
           && _settings.Layout.DimensionWindows == DimensionWindows
           && _settings.Layout.DimensionDoors == DimensionDoors
           && _settings.Layout.AllowDimensionsInOpenings == AllowDimensionsInOpenings
           && _settings.Layout.DimensionWallThickness == DimensionWallThickness
           && _settings.Layout.SkipOverallForShortChains == SkipOverallForShortChains
           && _settings.Layout.ShortChainMaxSegments == shortChainMaxSegments
           && _settings.Areas.IgnoreRoomSeparationLines == IgnoreRoomSeparationLines
           && _settings.Areas.IgnoreBeaconPartitions == IgnoreBeaconPartitions
           && string.Equals(_settings.Areas.BeaconPartitionText, beaconText, StringComparison.Ordinal)) {
            return null;
        }
        _settings.Debug.Enabled = DebugMode;
        _settings.Layout.DimensionWindows = DimensionWindows;
        _settings.Layout.DimensionDoors = DimensionDoors;
        _settings.Layout.AllowDimensionsInOpenings = AllowDimensionsInOpenings;
        _settings.Layout.DimensionWallThickness = DimensionWallThickness;
        _settings.Layout.SkipOverallForShortChains = SkipOverallForShortChains;
        _settings.Layout.ShortChainMaxSegments = shortChainMaxSegments;
        _settings.Areas.IgnoreRoomSeparationLines = IgnoreRoomSeparationLines;
        _settings.Areas.IgnoreBeaconPartitions = IgnoreBeaconPartitions;
        _settings.Areas.BeaconPartitionText = beaconText;
        try {
            _settingsReader.Save(_settings, SettingsPath);
            return null;
        } catch(InvalidOperationException ex) {
            return ex.Message;
        }
    }

    private string BuildResultMessage(RoomDimensioningResult result) {
        var lines = new List<string> {
            $"{Localize("RoomDimensioningResult.Rooms")} {result.Rooms.Count}",
            $"{Localize("RoomDimensioningResult.Unmatched")} {result.UnmatchedRoomCount}",
            $"{Localize("RoomDimensioningResult.RoomErrors")} {result.RoomErrorCount}",
            $"{Localize("RoomDimensioningResult.Lines")} {result.LineCount}",
            $"{Localize("RoomDimensioningResult.LinesWithoutReference")} {result.LinesWithoutReferenceCount}",
            $"{Localize("RoomDimensioningResult.Dimensions")} {result.DimensionOkCount} / {result.DimensionCount}",
            $"{Localize("RoomDimensioningResult.Deleted")} {result.DeletedDimensionCount}",
            $"{Localize("RoomDimensioningResult.Warnings")} {result.Warnings.Count}"
        };
        if(result.Areas.Count > 0) {
            lines.Add($"{Localize("RoomDimensioningResult.Areas")} {result.Areas.Count}");
            lines.Add($"{Localize("RoomDimensioningResult.AreaErrors")} {result.AreaErrorCount}");
            foreach(var area in result.Areas.Where(a => a.Contour.Error != null).Take(3)) {
                lines.Add($"[{string.Join(", ", area.MemberContours.Select(c => c.Room.Number))}]: "
                          + area.Contour.Error);
            }
        }
        if(result.DebugLineCount > 0) {
            lines.Add($"{Localize("RoomDimensioningResult.DebugLines")} {result.DebugLineCount}");
        }
        if(result.ImagePath != null) {
            lines.Add($"{Localize("RoomDimensioningResult.Image")} {result.ImagePath}");
        }
        if(result.ImageError != null) {
            lines.Add($"{Localize("RoomDimensioningResult.ImageError")} {result.ImageError}");
        }
        if(result.DumpPath != null) {
            lines.Add($"{Localize("RoomDimensioningResult.Dump")} {result.DumpPath}");
        }
        if(result.DumpError != null) {
            lines.Add($"{Localize("RoomDimensioningResult.DumpError")} {result.DumpError}");
        }
        return string.Join(Environment.NewLine, lines);
    }

    /// <remarks>
    /// Проверки идут в порядке элементов окна сверху вниз.
    /// </remarks>
    private bool CanAcceptView() {
        if(_revitRepository.ActiveView is not ViewPlan) {
            ErrorText = Localize("RoomDimensioningWindow.ViewNotViewPlan");
            return false;
        }
        if(!string.IsNullOrEmpty(SettingsErrorText)) {
            ErrorText = SettingsErrorText;
            return false;
        }
        if(_settings is null) {
            ErrorText = Localize("RoomDimensioningWindow.SettingsFileNotSelected");
            return false;
        }
        if(SkipOverallForShortChains && !TryGetShortChainMaxSegments(out _)) {
            ErrorText = Localize("RoomDimensioningWindow.ShortChainMaxSegmentsInvalid");
            return false;
        }
        // Проверяем типоразмеры только у типов, помещения которых есть на виде
        var missingDimensionType = RoomTypeSummaries
            .FirstOrDefault(s => s.RoomCount > 0 && !s.DimensionTypeFound);
        if(missingDimensionType != null) {
            ErrorText = $"{Localize("RoomDimensioningWindow.DimensionTypeNotFound")} " +
                        $"{missingDimensionType.DimensionTypeName}";
            return false;
        }
        if(RoomTypeSummaries.All(s => s.RoomCount == 0)) {
            ErrorText = Localize("RoomDimensioningWindow.NoMatchedRooms");
            return false;
        }
        ErrorText = string.Empty;
        return true;
    }

    private bool TryGetShortChainMaxSegments(out int count) {
        return int.TryParse(ShortChainMaxSegmentsText, NumberStyles.None, CultureInfo.InvariantCulture, out count)
               && LayoutSettings.IsValidShortChainMaxSegments(count);
    }

    private void SaveConfig() {
        RevitSettings setting = _pluginConfig.GetSettings(_revitRepository.Document)
                                ?? _pluginConfig.AddSettings(_revitRepository.Document);
        setting.RoomDimensioningSettingsPath = SettingsPath;
        _pluginConfig.SaveProjectConfig();
    }

    private string Localize(string key) {
        return _localizationService.GetLocalizedString(key);
    }
}

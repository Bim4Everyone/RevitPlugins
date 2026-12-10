using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;

using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Models.Rules;
using RevitLintelsManager.Models.Settings;
using RevitLintelsManager.Services.Rules;
using RevitLintelsManager.Services.Settings;

namespace RevitLintelsManager.ViewModels;

internal class PlacementSettingsViewModel : BaseViewModel {
    private readonly ISettingsCommandFactory _commandFactory;
    private readonly ISettingsDialogService _dialogs;
    private readonly FamilySettingsViewModel _familySettings;
    private readonly GeneralSettingsViewModel _generalSettings;
    private readonly ILocalizationService _localization;
    private readonly IMessageBoxService _messages;
    private readonly IOpenFileDialogService _openDialog;

    private readonly ISettingsCatalog _repository;
    private readonly ISaveFileDialogService _saveDialog;
    private readonly ILintelConfigRuleSerializer _serializer;
    private readonly LintelManagerSettings _settings;
    private readonly ILintelConfigRuleStorage _storage;
    private readonly PluginConfig.SystemPluginConfig _systemConfig;
    private ObservableCollection<string> _lintelTypes;
    private LintelConfigRuleViewModel _selectedConfig;
    private bool _updating;

    /// <summary>Связывает команды редактора с каталогами, файлами правил и диалогами.</summary>
    public PlacementSettingsViewModel(
        ISettingsCatalog repository,
        PluginConfig.SystemPluginConfig systemConfig,
        ILocalizationService localization,
        ILintelConfigRuleStorage storage,
        ILintelConfigRuleSerializer serializer,
        ILintelConfigRuleResolver resolver,
        ISettingsDialogService dialogs,
        IOpenFileDialogService openDialog,
        ISaveFileDialogService saveDialog,
        IMessageBoxService messages,
        FamilySettingsViewModel familySettings,
        GeneralSettingsViewModel generalSettings,
        LintelManagerSettings settings,
        ISettingsCommandFactory commandFactory) {
        _repository = repository;
        _systemConfig = systemConfig;
        _localization = localization;
        _storage = storage;
        _serializer = serializer;
        _dialogs = dialogs;
        _commandFactory = commandFactory;
        _openDialog = openDialog;
        _saveDialog = saveDialog;
        _messages = messages;
        _familySettings = familySettings;
        _generalSettings = generalSettings;
        _settings = settings;
        CreateConfigCommand = commandFactory.CreateAsync(CreateConfigAsync);
        ImportConfigCommand = commandFactory.CreateAsync(ImportConfigAsync);
        SaveConfigCommand = commandFactory.Create(SaveConfig, () => CanEditRules);
        SaveAsConfigCommand = commandFactory.Create(SaveAsConfig, () => SelectedConfig is not null);
        DeleteConfigCommand = commandFactory.Create(DeleteConfig, () => CanEditRules);
        CopyConfigCommand = commandFactory.Create(CopyConfig, () => SelectedConfig is not null);
        AddPlaceRuleCommand = commandFactory.CreateAsync(AddPlaceRuleAsync, () => CanEditRules);
        RenamePlaceRuleCommand = commandFactory.CreateAsync<LintelPlaceRuleViewModel>(
            RenamePlaceRuleAsync,
            rule => CanEditRules && SelectedConfig.PlaceRules.Contains(rule));
        DeletePlaceRuleCommand = commandFactory.Create<LintelPlaceRuleViewModel>(
            DeletePlaceRule,
            rule => CanEditRules && SelectedConfig.PlaceRules.Contains(rule));
        AddRuleCommand = commandFactory.Create(AddRule, CanAddRule);
        DeleteRuleCommand = commandFactory.Create<LintelRuleViewModel>(
            DeleteRule,
            rule => CanEditRules && SelectedConfig.SelectedRule?.Rules.Contains(rule) == true);
        foreach(var config in resolver.LintelConfigRules) {
            Configs.Add(CreateConfigViewModel(config));
        }

        SelectedConfig = Configs
            .FirstOrDefault(config => SameName(config.Name, settings.LintelConfigRuleName));
        RefreshLintelTypes();
        RefreshWalls();
        _familySettings.SelectionChanged += RefreshLintelTypes;
        _generalSettings.StructureWallSelectionChanged += RefreshWalls;
    }

    public ObservableCollection<LintelConfigRuleViewModel> Configs { get; } = [];
    public ICommand CreateConfigCommand { get; }
    public ICommand ImportConfigCommand { get; }
    public ICommand SaveConfigCommand { get; }
    public ICommand SaveAsConfigCommand { get; }
    public ICommand DeleteConfigCommand { get; }
    public ICommand CopyConfigCommand { get; }
    public ICommand AddPlaceRuleCommand { get; }
    public ICommand RenamePlaceRuleCommand { get; }
    public ICommand DeletePlaceRuleCommand { get; }
    public ICommand AddRuleCommand { get; }
    public ICommand DeleteRuleCommand { get; }
    public bool CanEditRules => SelectedConfig is not null && !SelectedConfig.IsReadOnly;
    public bool IsReadOnly => !CanEditRules;

    public LintelConfigRuleViewModel SelectedConfig {
        get => _selectedConfig;
        set {
            RaiseAndSetIfChanged(ref _selectedConfig, value);
            RaisePropertyChanged(nameof(CanEditRules));
            RaisePropertyChanged(nameof(IsReadOnly));
            RefreshWalls();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public ObservableCollection<string> LintelTypes {
        get => _lintelTypes;
        private set => RaiseAndSetIfChanged(ref _lintelTypes, value);
    }

    public event Action RulesChanged;

    /// <summary>Собирает назначения типов стен по конфигурациям и группам.</summary>
    public LintelWallSettings[] GetWallSettings() {
        return Configs
            .SelectMany(config => config.PlaceRules
                .Select(rule => new LintelWallSettings(
                    config.Name,
                    rule.Name,
                    rule.Walls
                        .Where(wall => wall.IsChecked)
                        .Select(wall => wall.Name)
                        .ToArray())))
            .ToArray();
    }

    /// <summary>Возвращает первую ошибку выбранного набора правил.</summary>
    public string GetErrorText() {
        if(SelectedConfig is null) {
            return Text("Validation.SelectConfig");
        }

        string error = ValidateConfig(SelectedConfig);
        if(error is not null) {
            return error;
        }

        foreach(var config in Configs
                    .Where(config => config != SelectedConfig && config.IsDirty)) {
            error = ValidateConfig(config);
            if(error is not null) {
                return _localization.GetLocalizedString("Config.ValidationError", config.Name, error);
            }
        }

        return null;
    }

    /// <summary>Перечисляет файлы, которые затронет сохранение правил.</summary>
    public IEnumerable<string> GetPendingPaths() {
        return Configs
            .Where(config => config.IsDirty && !config.IsReadOnly)
            .Select(config => config.Name)
            .Select(name => _storage.GetProjectConfigRulePath(name)
                            ?? throw new IOException(Text("Validation.RulesFolder")));
    }

    /// <summary>Записывает подготовленные изменения конфигураций правил.</summary>
    public void SaveConfigs() {
        foreach(var config in Configs
                    .Where(config => config.IsDirty && !config.IsReadOnly)) {
            string path = _storage.GetProjectConfigRulePath(config.Name)
                          ?? throw new IOException(Text("Validation.RulesFolder"));
            _serializer.SaveConfigRule(config.GetConfig(), path);
        }
    }

    // Восстанавливает группы правил и отмечает только типы стен текущего проекта.
    private LintelConfigRuleViewModel CreateConfigViewModel(LintelConfigRule source) {
        var config = new LintelConfigRuleViewModel(
            source.RuleConfigName,
            SameName(source.RuleConfigName, PluginConfig.SystemPluginConfig.DefaultLintelConfigRuleName));
        foreach(var sourceRule in source.LintelPlaceRules ?? []) {
            var rule = CreatePlaceRule(
                config,
                sourceRule?.LintelPlaceRuleName ?? string.Empty,
                sourceRule?.LintelRules ?? []);
            var names = (_settings.LintelWallSettings ?? [])
                .Where(setting => setting is not null
                                  && SameName(setting.RuleConfigName, config.Name)
                                  && setting.LintelPlaceRuleName == rule.Name)
                .SelectMany(setting => setting.WallTypeNames ?? [])
                .ToHashSet();
            foreach(var wall in rule.Walls) {
                wall.IsChecked = names.Contains(wall.Name);
            }

            config.PlaceRules.Add(rule);
        }

        config.SelectedRule = config.PlaceRules
            .FirstOrDefault();
        config.IsDirty = false;
        return config;
    }

    // Восстанавливает группу и подключает обработку изменений диапазонов и стен.
    private LintelPlaceRuleViewModel CreatePlaceRule(
        LintelConfigRuleViewModel config,
        string name,
        IEnumerable<LintelRule> rules) {
        var rule = new LintelPlaceRuleViewModel(
            name,
            rules,
            _repository.WallTypes
                .OrderBy(wall => wall.Name)
                .Select(wall => new WallTypeViewModel(wall.Name)),
            _commandFactory);
        rule.Changed += () => {
            if(_updating) {
                return;
            }

            if(!config.IsReadOnly) {
                config.IsDirty = true;
            }

            RefreshWalls();
            RulesChanged?.Invoke();
            CommandManager.InvalidateRequerySuggested();
        };
        return rule;
    }

    // Обновляет варианты типоразмеров после выбора семейства перемычки.
    private void RefreshLintelTypes() {
        var family = _familySettings.GetSelectedFamilies()
            .FirstOrDefault();
        LintelTypes = new ObservableCollection<string>(
            (family?.FamilySymbols ?? [])
            .Select(symbol => symbol.Name)
            .OrderBy(name => name));
        CommandManager.InvalidateRequerySuggested();
    }

    // Обновляет доступность стен, сохраняя загруженные назначения при открытии настройки.
    private void RefreshWalls(string newlySelectedWall = null) {
        if(_updating) {
            return;
        }

        _updating = true;
        try {
            var structureNames = _generalSettings.GetStructureWallNames()
                .ToHashSet();
            foreach(var config in Configs) {
                foreach(var rule in config.PlaceRules) {
                    var usedNames = config.PlaceRules
                        .Where(other => other != rule)
                        .SelectMany(other => other.Walls
                            .Where(wall => wall.IsChecked))
                        .Select(wall => wall.Name)
                        .ToHashSet();
                    foreach(var wall in rule.Walls) {
                        bool isStructural = structureNames.Contains(wall.Name);
                        if(newlySelectedWall is not null
                           && wall.Name == newlySelectedWall) {
                            wall.IsChecked = false;
                        }

                        wall.IsAvailable = wall.IsChecked || (!isStructural && !usedNames.Contains(wall.Name));
                    }

                    rule.ApplySearchWalls();
                }
            }
        } finally {
            _updating = false;
        }
    }

    // Проверяет диапазоны и конфликты назначений выбранной конфигурации.
    private string ValidateConfig(LintelConfigRuleViewModel config) {
        if(!LintelConfigRuleStorage.IsValidRuleName(config.Name)
           || config.PlaceRules.Count == 0) {
            return Text("Validation.ConfigRules");
        }

        var types = LintelTypes
            .ToHashSet();
        var structureNames = _generalSettings.GetStructureWallNames()
            .ToHashSet();
        var usedWalls = new HashSet<string>();
        var ruleNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string configError = null;
        foreach(var rule in config.PlaceRules) {
            string error = string.IsNullOrWhiteSpace(rule.Name) || !ruleNames.Add(rule.Name)
                ? Text("Validation.RuleName")
                : null;
            if(rule.Rules.Count == 0) {
                error ??= Text("Validation.EmptyRules");
            }

            int? previousMaxWidth = null;
            foreach(var row in rule.Rules) {
                string rowError;
                if(!row.TryGetRule(out var typedRule)) {
                    rowError = Text("Validation.RuleDimensions");
                    previousMaxWidth = null;
                } else {
                    string key = LintelRuleValidator.GetErrorKey(typedRule, previousMaxWidth, types);
                    rowError = key is null
                        ? null
                        : Text(key);
                    previousMaxWidth = typedRule.MaxWidth;
                }

                if(row.ErrorText != rowError) {
                    row.ErrorText = rowError;
                }

                error ??= rowError;
            }

            foreach(var wall in rule.Walls
                        .Where(wall => wall.IsChecked)) {
                if(structureNames.Contains(wall.Name)) {
                    error ??= Text("Manager.Validation.StructureRuleConflict");
                }

                if(!usedWalls.Add(wall.Name)) {
                    error ??= Text("Validation.DuplicateWall");
                }
            }

            if(rule.ErrorText != error) {
                rule.ErrorText = error;
            }

            configError ??= error;
        }

        return configError;
    }

    // Запрашивает уникальное имя и добавляет пустой набор правил.
    private async Task CreateConfigAsync() {
        string name = await _dialogs.RequestNameAsync(
            Text("Config.Create"),
            UniqueName(Text("Config.NewName")),
            IsNewConfigName);
        if(name is null) {
            return;
        }

        var config = CreateConfigViewModel(new LintelConfigRule(name, []));
        Configs.Add(config);
        SelectedConfig = config;
        AddPlaceRule(config, Text("LintelConfigRuleResolver.DefaultRuleWallName"));
    }

    // Читает выбранный файл правил и добавляет его в редактор.
    private async Task ImportConfigAsync() {
        _openDialog.Filter = Text("Config.JsonFilter");
        _openDialog.Multiselect = false;
        if(!_openDialog.ShowDialog()) {
            return;
        }

        try {
            var source = _serializer.LoadConfigRule(_openDialog.File.FullName);
            if(source?.LintelPlaceRules is null) {
                throw new InvalidDataException(Text("Config.InvalidFile"));
            }

            string name = Path.GetFileNameWithoutExtension(_openDialog.File.FullName);
            if(!IsNewConfigName(name)) {
                name = await _dialogs.RequestNameAsync(Text("Config.Import"), UniqueName(name), IsNewConfigName);
            }

            if(name is null) {
                return;
            }

            source.RuleConfigName = name;
            var config = CreateConfigViewModel(source);
            config.IsDirty = true;
            Configs.Add(config);
            SelectedConfig = config;
        } catch(Exception ex) {
            ShowError(ex);
        }
    }

    // Записывает выбранный набор в соответствующий файл проекта.
    private void SaveConfig() {
        var config = SelectedConfig;
        string error = ValidateConfig(config);
        if(error is not null) {
            ShowError(new InvalidDataException(error));
            return;
        }

        string path = _storage.GetProjectConfigRulePath(config.Name)
                      ?? throw new IOException(Text("Validation.RulesFolder"));
        _serializer.SaveConfigRule(config.GetConfig(), path);
        config.IsDirty = false;
    }

    // Сохраняет копию набора в выбранный файл с подтверждением замены.
    private void SaveAsConfig() {
        string error = ValidateConfig(SelectedConfig);
        if(error is not null) {
            ShowError(new InvalidDataException(error));
            return;
        }

        _saveDialog.Filter = Text("Config.JsonFilter");
        _saveDialog.DefaultExt = ".json";
        _saveDialog.AddExtension = true;
        if(!_saveDialog.ShowDialog(_storage.ProjectConfigRuleDirectory, UniqueName(SelectedConfig.Name) + ".json")) {
            return;
        }

        try {
            string name = Path.GetFileNameWithoutExtension(_saveDialog.File.FullName);
            if(!LintelConfigRuleStorage.IsValidRuleName(name)
               || SameName(name, PluginConfig.SystemPluginConfig.DefaultLintelConfigRuleName)) {
                throw new InvalidDataException(Text("Dialog.InvalidName"));
            }

            var existing = Configs
                .FirstOrDefault(config => SameName(config.Name, name));
            if(existing is not null
               && existing != SelectedConfig
               && !Confirm(Text("Config.ReplaceConfirm"))) {
                return;
            }

            var source = SelectedConfig.GetConfig();
            source.RuleConfigName = name;
            _serializer.SaveConfigRule(source, _saveDialog.File.FullName);
            var newConfig = CloneConfig(SelectedConfig, source);
            if(existing is not null) {
                Configs.Remove(existing);
            }

            Configs.Add(newConfig);
            SelectedConfig = newConfig;
        } catch(Exception ex) {
            ShowError(ex);
        }
    }

    // Создаёт независимую копию выбранной конфигурации с уникальным именем.
    private void CopyConfig() {
        string projectName = _repository.ProjectTitle;
        foreach(char invalid in Path.GetInvalidFileNameChars()) {
            projectName = projectName.Replace(invalid, '_');
        }

        string baseName = SelectedConfig.Name + "_" + projectName;
        if(baseName.Length > 140) {
            baseName = baseName.Substring(0, 140).TrimEnd(' ', '.');
        }

        var source = SelectedConfig.GetConfig();
        source.RuleConfigName = UniqueName(baseName);
        var config = CloneConfig(SelectedConfig, source);
        Configs.Add(config);
        SelectedConfig = config;
    }

    // Копирует введённые диапазоны и назначения стен из исходной конфигурации.
    private LintelConfigRuleViewModel CloneConfig(LintelConfigRuleViewModel original, LintelConfigRule source) {
        var config = CreateConfigViewModel(source);
        for(int index = 0; index < config.PlaceRules.Count; index++) {
            for(int rowIndex = 0; rowIndex < config.PlaceRules[index].Rules.Count; rowIndex++) {
                var originalRow = original.PlaceRules[index].Rules[rowIndex];
                var row = config.PlaceRules[index].Rules[rowIndex];
                row.MinWidthText = originalRow.MinWidthText;
                row.MaxWidthText = originalRow.MaxWidthText;
                row.WallSupportText = originalRow.WallSupportText;
                row.LintelType = originalRow.LintelType;
            }

            var names = original.PlaceRules[index]
                .Walls
                .Where(wall => wall.IsChecked)
                .Select(wall => wall.Name)
                .ToHashSet();
            foreach(var wall in config.PlaceRules[index].Walls) {
                wall.IsChecked = names.Contains(wall.Name);
            }
        }

        config.IsDirty = true;
        return config;
    }

    // Удаляет пользовательскую конфигурацию сразу после подтверждения.
    private void DeleteConfig() {
        var config = SelectedConfig;
        if(!Confirm(Text("Config.DeleteConfirm") + Environment.NewLine + config.Name)) {
            return;
        }

        string path = _storage.GetProjectConfigRulePath(config.Name)
                      ?? throw new IOException(Text("Validation.RulesFolder"));
        File.Delete(path);
        Configs.Remove(config);
        SelectedConfig = Configs
            .FirstOrDefault();
    }

    // Запрашивает имя новой группы в выбранном наборе правил.
    private async Task AddPlaceRuleAsync() {
        var config = SelectedConfig;
        string name = await _dialogs.RequestNameAsync(
            Text("Rule.Create"),
            UniqueRuleName(config, Text("LintelConfigRuleResolver.DefaultRuleWallName")),
            value => IsNewRuleName(config, value, null));
        if(name is not null) {
            AddPlaceRule(config, name);
        }
    }

    // Добавляет группу и обновляет доступные для назначения стены.
    private void AddPlaceRule(LintelConfigRuleViewModel config, string name) {
        var rule = CreatePlaceRule(
            config,
            name,
            [
                new LintelRule(
                    (int) PluginConfig.SystemPluginConfig.DefaultMinWidthMm,
                    (int) PluginConfig.SystemPluginConfig.DefaultMaxWidthMm,
                    (int) PluginConfig.SystemPluginConfig.DefaultWallSupportMm,
                    PluginConfig.SystemPluginConfig.DefaultLintelType)
            ]);
        config.PlaceRules.Add(rule);
        config.SelectedRule = rule;
        config.IsDirty = true;
        RefreshWalls();
        RulesChanged?.Invoke();
    }

    // Проверяет уникальность нового имени группы в текущем наборе.
    private async Task RenamePlaceRuleAsync(LintelPlaceRuleViewModel rule) {
        var config = SelectedConfig;
        string name = await _dialogs.RequestNameAsync(
            Text("Rule.Rename"),
            rule.Name,
            value => IsNewRuleName(config, value, rule));
        if(name is not null) {
            rule.Name = name;
            config.IsDirty = true;
        }
    }

    // Удаляет выбранную группу и освобождает её назначения стен.
    private void DeletePlaceRule(LintelPlaceRuleViewModel rule) {
        int index = SelectedConfig.PlaceRules.IndexOf(rule);
        bool isSelected = SelectedConfig.SelectedRule == rule;
        SelectedConfig.PlaceRules.Remove(rule);
        if(isSelected) {
            SelectedConfig.SelectedRule = SelectedConfig.PlaceRules
                .ElementAtOrDefault(Math.Min(index, SelectedConfig.PlaceRules.Count - 1));
        }

        SelectedConfig.IsDirty = true;
        RefreshWalls();
    }

    // Проверяет доступность добавления диапазона в выбранной группе.
    private bool CanAddRule() {
        return CanEditRules
               && SelectedConfig.SelectedRule is not null
               && (!int.TryParse(
                       SelectedConfig.SelectedRule.Rules
                           .LastOrDefault()
                           ?.MaxWidthText,
                       out int max)
                   || max < int.MaxValue);
    }

    // Начинает новый диапазон за верхней границей предыдущего.
    private void AddRule() {
        var rules = SelectedConfig.SelectedRule.Rules;
        bool hasPreviousMaxWidth = int.TryParse(
            rules
                .LastOrDefault()
                ?.MaxWidthText,
            out int previousMaxWidth);
        int min = hasPreviousMaxWidth
            ? previousMaxWidth + 1
            : (int) PluginConfig.SystemPluginConfig.DefaultMinWidthMm;
        int max = hasPreviousMaxWidth
            ? (int) Math.Min((long) previousMaxWidth + PluginConfig.SystemPluginConfig.WidthRangeStepMm, int.MaxValue)
            : (int) PluginConfig.SystemPluginConfig.DefaultMaxWidthMm;
        rules.Add(
            new LintelRuleViewModel(
                new LintelRule(
                    min,
                    max,
                    (int) PluginConfig.SystemPluginConfig.DefaultWallSupportMm,
                    rules
                        .LastOrDefault()
                        ?.LintelType
                    ?? string.Empty)));
    }

    // Удаляет выбранный диапазон из группы правил.
    private void DeleteRule(LintelRuleViewModel rule) {
        SelectedConfig.SelectedRule?.Rules.Remove(rule);
    }

    // Проверяет допустимость и уникальность имени конфигурации.
    private bool IsNewConfigName(string name) {
        return LintelConfigRuleStorage.IsValidRuleName(name)
               && !SameName(name, PluginConfig.SystemPluginConfig.DefaultLintelConfigRuleName)
               && !Configs
                   .Any(config => SameName(config.Name, name));
    }

    // Подбирает свободное имя конфигурации для копии.
    private string UniqueName(string baseName) {
        foreach(char invalid in Path.GetInvalidFileNameChars()) {
            baseName = baseName.Replace(invalid, '_');
        }

        baseName = baseName.Trim().TrimEnd('.');
        if(baseName.Length > 125) {
            baseName = baseName.Substring(0, 125).TrimEnd(' ', '.');
        }

        if(!LintelConfigRuleStorage.IsValidRuleName(baseName)) {
            baseName = Text("Config.NewName");
        }

        string name = baseName;
        int index = 2;
        while(!IsNewConfigName(name)) {
            name = baseName + "_" + (index++).ToString(CultureInfo.InvariantCulture);
        }

        return name;
    }

    // Проверяет имя группы с учётом текущего редактирования.
    private static bool IsNewRuleName(
        LintelConfigRuleViewModel config,
        string name,
        LintelPlaceRuleViewModel current) {
        return !string.IsNullOrWhiteSpace(name)
               && !config.PlaceRules
                   .Any(rule =>
                       rule != current && SameName(rule.Name, name));
    }

    // Подбирает свободное имя группы в выбранной конфигурации.
    private static string UniqueRuleName(LintelConfigRuleViewModel config, string baseName) {
        string name = baseName;
        int index = 2;
        while(!IsNewRuleName(config, name, null)) {
            name = baseName + " " + (index++).ToString(CultureInfo.InvariantCulture);
        }

        return name;
    }

    // Сравнивает имена конфигураций без учёта регистра.
    private static bool SameName(string first, string second) {
        return string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    }

    // Возвращает подпись редактора на языке окна.
    private string Text(string key) {
        return _localization.GetLocalizedString(key);
    }

    // Запрашивает подтверждение операции с правилами.
    private bool Confirm(string message) {
        return _messages.Show(
                   message,
                   Text("MainWindow.Title"),
                   MessageBoxButton.YesNo,
                   MessageBoxImage.Question)
               == MessageBoxResult.Yes;
    }

    // Показывает ошибку чтения или записи выбранного файла.
    private void ShowError(Exception exception) {
        _messages.Show(
            _localization.GetLocalizedString("Config.OperationFailed", exception.Message),
            Text("Common.Error"),
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }
}

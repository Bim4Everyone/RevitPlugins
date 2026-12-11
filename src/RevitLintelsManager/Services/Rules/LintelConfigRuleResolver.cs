using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using dosymep.SimpleServices;

using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Models.Rules;

namespace RevitLintelsManager.Services.Rules;

internal class LintelConfigRuleResolver(
    ILoggerService loggerService,
    ILintelConfigRuleStorage storage,
    ILintelConfigRuleSerializer serializer,
    PluginConfig.SystemPluginConfig systemPluginConfig,
    ILocalizationService localization)
    : ILintelConfigRuleResolver {
    private readonly ILoggerService _loggerService = loggerService;
    private readonly ILintelConfigRuleSerializer _serializer = serializer;
    private readonly ILintelConfigRuleStorage _storage = storage;
    private readonly PluginConfig.SystemPluginConfig _systemPluginConfig = systemPluginConfig;
    private readonly LintelConfigRuleValidator _validator = new();
    private IList<LintelConfigRule> _configs;

    public IList<string> LoadErrors { get; } = new List<string>();
    public IList<LintelConfigRule> LintelConfigRules => _configs ??= LoadConfigs();

    /// <inheritdoc />
    public LintelConfigRule GetLintelConfigRule(string name) {
        return LintelConfigRules
            .FirstOrDefault(config =>
                string.Equals(config.RuleConfigName, name, StringComparison.OrdinalIgnoreCase));
    }

    // Загружает пользовательские правила и корпоративный шаблон.
    private IList<LintelConfigRule> LoadConfigs() {
        var configs = new List<LintelConfigRule>();
        foreach(string path in _storage.ProjectConfigRulePaths) {
            var config = LoadConfig(path);
            if(config is not null
               && !configs
                   .Any(item => string.Equals(
                       item.RuleConfigName,
                       config.RuleConfigName,
                       StringComparison.OrdinalIgnoreCase))) {
                configs.Add(config);
            }
        }

        var template = LoadConfig(_storage.TemplateConfigRulePath, true);
        if(template is not null) {
            template.RuleConfigName = PluginConfig.SystemPluginConfig.DefaultLintelConfigRuleName;
            var local = configs.Find(config => string.Equals(
                config.RuleConfigName,
                template.RuleConfigName,
                StringComparison.OrdinalIgnoreCase));
            if(!_validator.Validate(template, local)) {
                UpdateLocalTemplate(template);
            }

            configs.Remove(local);
            configs.Insert(0, template);
        }

        return configs;
    }

    // Обновляет локальную копию, сохраняя доступ к корпоративным правилам при ошибке записи.
    private void UpdateLocalTemplate(LintelConfigRule template) {
        string path = _storage.GetProjectConfigRulePath(template.RuleConfigName);
        if(string.IsNullOrEmpty(path)) {
            return;
        }

        try {
            _serializer.SaveConfigRule(template, path);
            LoadErrors.Remove(
                LoadErrors
                    .FirstOrDefault(error =>
                        string.Equals(error, path, StringComparison.OrdinalIgnoreCase)));
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) {
            _loggerService.Error(localization.GetLocalizedString("Config.RuleSaveFailed", path, ex.Message));
        }
    }

    // Читает один файл и фиксирует ошибку загрузки.
    private LintelConfigRule LoadConfig(string path, bool isTemplate = false) {
        if(string.IsNullOrEmpty(path)) {
            return null;
        }

        try {
            var config = _serializer.LoadConfigRule(path);
            if(config?.LintelPlaceRules is null
               || (isTemplate && !_validator.IsValidTemplate(config))) {
                throw new InvalidDataException(localization.GetLocalizedString("Config.InvalidFile"));
            }

            config.RuleConfigName = Path.GetFileNameWithoutExtension(path);
            return config;
        } catch(Exception ex) {
            _loggerService.Error(localization.GetLocalizedString("Config.RuleLoadFailed", path, ex.Message));
            LoadErrors.Add(path);
            return null;
        }
    }
}

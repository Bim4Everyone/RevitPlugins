using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using dosymep.Bim4Everyone;
using dosymep.SimpleServices;

using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Services.Rules;

internal class LintelConfigRuleStorage(
    ILoggerService loggerService,
    PluginConfig.SystemPluginConfig systemPluginConfig,
    ILocalizationService localization)
    : ILintelConfigRuleStorage {
    private readonly ILoggerService _loggerService = loggerService;
    private readonly PluginConfig.SystemPluginConfig _systemPluginConfig = systemPluginConfig;

    public string ProjectConfigRuleDirectory => GetProjectConfigRuleDirectory();
    public string TemplateConfigRulePath => GetTemplateConfigRulePath();
    public IList<string> ProjectConfigRulePaths => GetProjectConfigRulePaths();

    // Метод получения пути сохраняемого пользовательского конфига
    /// <inheritdoc />
    public string GetProjectConfigRulePath(string lintelConfigRuleName) {
        if(!IsValidRuleName(lintelConfigRuleName)) {
            throw new ArgumentException(
                localization.GetLocalizedString("Dialog.InvalidName"),
                nameof(lintelConfigRuleName));
        }

        string directory = ProjectConfigRuleDirectory;
        return !Directory.Exists(directory)
            ? null
            : Path.Combine(directory, lintelConfigRuleName + ".json");
    }

    /// <summary>Проверяет допустимость имени файла правил.</summary>
    public static bool IsValidRuleName(string name) {
        if(string.IsNullOrWhiteSpace(name)
           || name.Length > 150
           || name != name.Trim()
           || name.EndsWith(".", StringComparison.Ordinal)
           || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) {
            return false;
        }

        string stem = name.Split('.')[0];
        string[] reservedNames = ["CON", "PRN", "AUX", "NUL", "CLOCK$"];
        return !reservedNames
                   .Contains(stem, StringComparer.OrdinalIgnoreCase)
               && !Enumerable.Range(1, 9)
                   .Any(index =>
                       string.Equals(stem, "COM" + index, StringComparison.OrdinalIgnoreCase)
                       || string.Equals(stem, "LPT" + index, StringComparison.OrdinalIgnoreCase));
    }

    // Метод получения папки пользовательских конфигов
    private string GetProjectConfigRuleDirectory() {
        string directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            PluginConfig.SystemPluginConfig.DefaultSettingFolderName,
            ModuleEnvironment.RevitVersion,
            nameof(RevitLintelsManager),
            PluginConfig.SystemPluginConfig.DefaultRuleFolderName);

        try {
            Directory.CreateDirectory(directory);
            return directory;
        } catch(Exception ex) {
            _loggerService.Error(
                localization.GetLocalizedString("Config.RulesFolderAccessFailed", directory, ex.Message));
            return null;
        }
    }

    // Метод получения корпоративного конфига
    private string GetTemplateConfigRulePath() {
        string directory = Path.Combine(
            PluginConfig.SystemPluginConfig.DefaultSettingPath,
            ModuleEnvironment.RevitVersion,
            nameof(RevitLintelsManager));

        string path = Path.Combine(
            directory,
            PluginConfig.SystemPluginConfig.DefaultLintelConfigRuleName + ".json");

        if(Directory.Exists(directory)
           && File.Exists(path)) {
            return path;
        }

        return null;
    }

    // Метод получения всех конфигов из папки пользователя
    private IList<string> GetProjectConfigRulePaths() {
        string directory = ProjectConfigRuleDirectory;
        try {
            return !Directory.Exists(directory)
                ? []
                : Directory.GetFiles(directory, "*.json");
        } catch(Exception ex) {
            _loggerService.Error(
                localization.GetLocalizedString("Config.RulesFolderAccessFailed", directory, ex.Message));
            return [];
        }
    }
}

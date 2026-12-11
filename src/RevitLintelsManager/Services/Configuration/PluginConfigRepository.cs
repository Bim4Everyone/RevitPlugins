using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Models.Settings;
using RevitLintelsManager.Services.Revit;
using RevitLintelsManager.Services.Settings;

namespace RevitLintelsManager.Services.Configuration;

internal class PluginConfigRepository(
    PluginConfig pluginConfig,
    PluginConfig.SystemPluginConfig systemPluginConfig,
    RevitRepository revitRepository,
    ISettingsCatalog settingsCatalog) : IPluginConfigRepository {
    private readonly PluginConfig _pluginConfig = pluginConfig;
    private readonly RevitRepository _revitRepository = revitRepository;
    private readonly ISettingsCatalog _settingsCatalog = settingsCatalog;
    private readonly PluginConfig.SystemPluginConfig _systemPluginConfig = systemPluginConfig;

    public string ConfigPath => _pluginConfig.ProjectConfigPath;

    /// <inheritdoc />
    public LintelManagerSettings LoadSettings() {
        var setting = _pluginConfig.GetSettings(_revitRepository.Document);
        return setting?.LintelManagerSettings;
    }

    /// <inheritdoc />
    public void SaveSettings(LintelManagerSettings lintelManagerSettings) {
        var setting = _pluginConfig.GetSettings(_revitRepository.Document)
                      ?? _pluginConfig.AddSettings(_revitRepository.Document);

        var previousSettings = setting.LintelManagerSettings;
        setting.LintelManagerSettings = lintelManagerSettings;
        try {
            _pluginConfig.SaveProjectConfig();
        } catch {
            setting.LintelManagerSettings = previousSettings;
            throw;
        }
    }

    /// <inheritdoc />
    public LintelManagerSettings GetDefaultLintelManagerSettings() {
        var catalog = _settingsCatalog.GetStructureTypes()
            .ToLookup(type => type.Settings.GetKey());
        var concrete = FindDefaultTypes(
                catalog,
                _systemPluginConfig.ReinforcedConcreteCategories,
                PluginConfig.SystemPluginConfig.DefaultConcreteNames)
            .ToArray();
        var concreteKeys = concrete
            .Select(type => type.GetKey())
            .ToHashSet();
        var steel = FindDefaultTypes(
                catalog,
                _systemPluginConfig.SteelCategories,
                PluginConfig.SystemPluginConfig.DefaultMetalNames)
            .Where(type => !concreteKeys.Contains(type.GetKey()))
            .ToArray();
        return new LintelManagerSettings {
            LintelFamilySettings = GetLintelFamilySettings(),
            OpeningFamilySettings = GetOpeningFamilySettings(),
            LintelConfigRuleName = PluginConfig.SystemPluginConfig.DefaultLintelConfigRuleName,
            LintelFixParamName = PluginConfig.SystemPluginConfig.DefaultLintelFixParamName,
            MinimalHeightAboveOpeningMm = PluginConfig.SystemPluginConfig.DefaultMinimalHeightAboveLintelMm,
            MinimalBearingMm = PluginConfig.SystemPluginConfig.DefaultMinimalBearingMm,
            MaximumCornerDistanceMm = PluginConfig.SystemPluginConfig.DefaultMaximumCornerDistanceMm,
            StructureWallTypeNames = [],
            ReinforcedConcreteTypes = concrete,
            SteelTypes = steel
        };
    }

    // Подбирает начальные отметки по фрагментам имён типа или семейства в разрешённых категориях.
    private static IEnumerable<StructureTypeSettings> FindDefaultTypes(
        ILookup<(string Category, string FamilyName, string TypeName), StructureTypeSelection> catalog,
        IReadOnlyList<BuiltInCategory> categories,
        IEnumerable<string> names) {
        string[] fragments = names
            .ToArray();
        var candidates = catalog
            .Select(group => group
                .First())
            .Where(type => fragments
                .Any(fragment =>
                    type.Settings.TypeName?.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0
                    || type.DisplayFamilyName?.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0))
            .Select(type => type.Settings);
        return LintelManagerConfigResolver.ResolveStructureTypes(candidates, categories, catalog)
            .Where(type => type.Resolution == StructureTypeResolution.Resolved)
            .Select(type => type.Settings);
    }

    // Создаёт настройки семейства перемычки по умолчанию.
    private LintelFamilySettings GetLintelFamilySettings() {
        return new LintelFamilySettings(
            PluginConfig.SystemPluginConfig.DefaultLintelFamilyName,
            PluginConfig.SystemPluginConfig.LintelWidthParamName,
            PluginConfig.SystemPluginConfig.LintelThicknessParamName,
            PluginConfig.SystemPluginConfig.LintelRightOffsetParamName,
            PluginConfig.SystemPluginConfig.LintelLeftOffsetParamName,
            PluginConfig.SystemPluginConfig.LintelRightCornerParamName,
            PluginConfig.SystemPluginConfig.LintelLeftCornerParamName,
            PluginConfig.SystemPluginConfig.LintelRightWeldingParamName,
            PluginConfig.SystemPluginConfig.LintelLeftWeldingParamName);
    }

    // Создаёт настройки семейств проёмов по умолчанию.
    private OpeningFamilySettings GetOpeningFamilySettings() {
        return new OpeningFamilySettings(PluginConfig.SystemPluginConfig.DefaultOpeningFamilyNames);
    }
}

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

internal class PluginConfigRepository(PluginConfig pluginConfig, SystemPluginConfig systemPluginConfig,
    RevitRepository revitRepository, ISettingsCatalog settingsCatalog) : IPluginConfigRepository {
    private readonly PluginConfig _pluginConfig = pluginConfig;
    private readonly SystemPluginConfig _systemPluginConfig = systemPluginConfig;
    private readonly RevitRepository _revitRepository = revitRepository;
    private readonly ISettingsCatalog _settingsCatalog = settingsCatalog;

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
        var concrete = FindDefaultTypes(catalog, _systemPluginConfig.ReinforcedConcreteCategories,
            _systemPluginConfig.DefaultConcreteNames)
            .ToArray();
        var concreteKeys = concrete
            .Select(type => type.GetKey())
            .ToHashSet();
        var steel = FindDefaultTypes(catalog, _systemPluginConfig.SteelCategories, _systemPluginConfig.DefaultMetalNames)
            .Where(type => !concreteKeys.Contains(type.GetKey()))
            .ToArray();
        return new LintelManagerSettings {
            LintelFamilySettings = GetLintelFamilySettings(),
            OpeningFamilySettings = GetOpeningFamilySettings(),
            LintelConfigRuleName = _systemPluginConfig.DefaultLintelConfigRuleName,
            LintelFixParamName = _systemPluginConfig.DefaultLintelFixParamName,
            MinimalHeightAboveOpeningMm = _systemPluginConfig.DefaultMinimalHeightAboveLintelMm,
            MinimalBearingMm = _systemPluginConfig.DefaultMinimalBearingMm,
            MaximumCornerDistanceMm = _systemPluginConfig.DefaultMaximumCornerDistanceMm,
            StructureWallTypeNames = [],
            ReinforcedConcreteTypes = concrete,
            SteelTypes = steel
        };
    }

    // Подбирает начальные отметки по фрагментам имён типа или семейства в разрешённых категориях.
    private static IEnumerable<StructureTypeSettings> FindDefaultTypes(
        ILookup<(string Category, string FamilyName, string TypeName), StructureTypeSelection> catalog,
        IReadOnlyList<BuiltInCategory> categories, IEnumerable<string> names) {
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
            lintelFamily: _systemPluginConfig.DefaultLintelFamilyName,
            lintelWidth: _systemPluginConfig.LintelWidthParamName,
            lintelThickness: _systemPluginConfig.LintelThicknessParamName,
            lintelRightOffset: _systemPluginConfig.LintelRightOffsetParamName,
            lintelLeftOffset: _systemPluginConfig.LintelLeftOffsetParamName,
            lintelRightCorner: _systemPluginConfig.LintelRightCornerParamName,
            lintelLeftCorner: _systemPluginConfig.LintelLeftCornerParamName,
            lintelRightWelding: _systemPluginConfig.LintelRightWeldingParamName,
            lintelLeftWelding: _systemPluginConfig.LintelLeftWeldingParamName);
    }

    // Создаёт настройки семейств проёмов по умолчанию.
    private OpeningFamilySettings GetOpeningFamilySettings() {
        return new OpeningFamilySettings(_systemPluginConfig.DefaultOpeningFamilyNames);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitLintelsManager.Models.Settings;

namespace RevitLintelsManager.Models.Configs;

internal class PluginConfigRepository : IPluginConfigRepository {
    private readonly PluginConfig _pluginConfig;
    private readonly SystemPluginConfig _systemPluginConfig;
    private readonly RevitRepository _revitRepository;
    private readonly ISettingsCatalog _settingsCatalog;

    /// <summary>Создаёт PluginConfigRepository с переданными зависимостями.</summary>
    public PluginConfigRepository(
        PluginConfig pluginConfig, 
        SystemPluginConfig systemPluginConfig, 
        RevitRepository revitRepository,
        ISettingsCatalog settingsCatalog) {
        _pluginConfig = pluginConfig;
        _systemPluginConfig = systemPluginConfig;
        _revitRepository = revitRepository;
        _settingsCatalog = settingsCatalog;
    }
    
    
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
        var catalog = _settingsCatalog.GetStructureTypes().ToLookup(type => type.Settings.GetKey());
        var concrete = FindDefaultTypes(catalog, _systemPluginConfig.ReinforcedConcreteCategories,
            _systemPluginConfig.DefaultConcreteNames).ToArray();
        var concreteKeys = concrete.Select(type => type.GetKey()).ToHashSet();
        var steel = FindDefaultTypes(catalog, _systemPluginConfig.SteelCategories, _systemPluginConfig.DefaultMetalNames)
            .Where(type => !concreteKeys.Contains(type.GetKey())).ToArray();
        return new LintelManagerSettings {
            LintelFamilySettings = GetLintelFamilySettings(),
            OpeningFamilySettings = GetOpeningFamilySettings(),
            LintelConfigRuleName = _systemPluginConfig.DefaultLintelConfigRuleName,
            LintelFixParamName = _systemPluginConfig.DefaultLintelFixParamName,
            MinimalHeightAboveOpeningMm = _systemPluginConfig.DefaultMinimalHeightAboveLintelMm,
            MinimalBearingMm = _systemPluginConfig.DefaultMinimalBearingMm,
            StructureWallTypeNames = [],
            ReinforcedConcreteTypes = concrete,
            SteelTypes = steel
        };
    }

    // Подбирает начальные отметки по фрагментам имён типа или семейства в разрешённых категориях.
    private static IEnumerable<StructureTypeSettings> FindDefaultTypes(
        ILookup<(string Category, string FamilyName, string TypeName), StructureTypeSelection> catalog,
        IReadOnlyList<BuiltInCategory> categories, IEnumerable<string> names) {
        var fragments = names.ToArray();
        var candidates = catalog.Select(group => group.First()).Where(type => fragments.Any(fragment =>
            type.Settings.TypeName?.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0
            || type.DisplayFamilyName?.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0))
            .Select(type => type.Settings);
        return LintelManagerConfigResolver.ResolveStructureTypes(candidates, categories, catalog)
            .Where(type => type.Resolution == StructureTypeResolution.Resolved).Select(type => type.Settings);
    }

    // Создаёт настройки семейства перемычки по умолчанию.
    private LintelFamilySettings GetLintelFamilySettings() {
        return  new LintelFamilySettings {
            LintelFamily = _systemPluginConfig.DefaultLintelFamilyName,
            LintelWidth = _systemPluginConfig.LintelWidthParamName,
            LintelThickness = _systemPluginConfig.LintelThicknessParamName,
            LintelRightOffset = _systemPluginConfig.LintelRightOffsetParamName,
            LintelLeftOffset = _systemPluginConfig.LintelLeftOffsetParamName,
            LintelRightCorner = _systemPluginConfig.LintelRightCornerParamName,
            LintelLeftCorner = _systemPluginConfig.LintelLeftCornerParamName,
            LintelRightWelding = _systemPluginConfig.LintelRightWeldingParamName,
            LintelLeftWelding = _systemPluginConfig.LintelLeftWeldingParamName
        };
    }

    // Создаёт настройки семейств проёмов по умолчанию.
    private OpeningFamilySettings GetOpeningFamilySettings() {
        return new OpeningFamilySettings {
            FamilyNames = _systemPluginConfig.DefaultOpeningFamilyNames,
            LintelOpeningHeight = _systemPluginConfig.OpeningHeightParamName,
            LintelOpeningWidth = _systemPluginConfig.OpeningWidthParamName
        };
    }
}

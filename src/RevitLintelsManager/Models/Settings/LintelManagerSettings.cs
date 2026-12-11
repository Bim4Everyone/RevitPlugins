using System.Collections.Generic;
using System.Linq;

using pyRevitLabs.Json;
using pyRevitLabs.Json.Linq;

using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Models.Settings;

internal class LintelManagerSettings {
    public LintelFamilySettings LintelFamilySettings { get; set; }
    public OpeningFamilySettings OpeningFamilySettings { get; set; }
    public string LintelConfigRuleName { get; set; }
    public string LintelFixParamName { get; set; }
    public double MinimalHeightAboveOpeningMm { get; set; }
    public IEnumerable<string> StructureWallTypeNames { get; set; }
    public double MatchAlignmentMm { get; set; } = PluginConfig.SystemPluginConfig.DefaultMatchAlignmentMm;
    public double MatchSearchMm { get; set; } = PluginConfig.SystemPluginConfig.DefaultMatchSearchMm;
    public string PhaseName { get; set; }
    public IEnumerable<LintelWallSettings> LintelWallSettings { get; set; } = [];
    public IEnumerable<StructureTypeSettings> ReinforcedConcreteTypes { get; set; }
    public IEnumerable<StructureTypeSettings> SteelTypes { get; set; }

    [JsonIgnore]
    public double? MinimalBearingMm {
        get => ReadBearing(SavedMinimalBearingMm);
        set =>
            SavedMinimalBearingMm = value.HasValue
                ? new JValue(value.Value)
                : null;
    }

    [JsonIgnore]
    public double? MaximumCornerDistanceMm {
        get => ReadBearing(SavedMaximumCornerDistanceMm);
        set =>
            SavedMaximumCornerDistanceMm = value.HasValue
                ? new JValue(value.Value)
                : null;
    }

    [JsonProperty(nameof(MinimalBearingMm))]
    public JToken SavedMinimalBearingMm { get; set; }

    [JsonProperty("MinimalBearingWithoutCornerMm")]
    public JToken SavedMaximumCornerDistanceMm { get; set; }

    // Отличает отсутствующее значение в старых настройках от явно записанного некорректного.
    private static double? ReadBearing(JToken token) {
        return token?.Type switch {
            null or JTokenType.Null => null,
            JTokenType.Integer or JTokenType.Float => (double?) token,
            _ => double.NaN
        };
    }

    /// <summary>Читает явный выбор ЖБ или преобразует унаследованный список стен в памяти.</summary>
    internal IEnumerable<StructureTypeSettings> GetReinforcedConcreteTypes() {
        return ReinforcedConcreteTypes
               ?? (StructureWallTypeNames ?? [])
               .Select(StructureTypeSettings.FromLegacyWall);
    }

    /// <summary>Подготавливает отдельный DTO для сохранения общих настроек, включая исходные legacy-данные.</summary>
    internal LintelManagerSettings WithGeneralSettings(
        double minimalBearingMm,
        double maximumCornerDistanceMm,
        IEnumerable<StructureTypeSettings> concreteTypes,
        IEnumerable<StructureTypeSettings> steelTypes) {
        var updated = (LintelManagerSettings) MemberwiseClone();
        updated.MinimalBearingMm = minimalBearingMm;
        updated.MaximumCornerDistanceMm = maximumCornerDistanceMm;
        updated.ReinforcedConcreteTypes = concreteTypes
            .ToArray();
        updated.SteelTypes = steelTypes
            .ToArray();
        return updated;
    }
}

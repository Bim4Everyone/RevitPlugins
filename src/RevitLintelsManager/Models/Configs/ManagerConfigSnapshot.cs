using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models.Configs;

/// <summary>Независимая конфигурация запуска; не содержит объектов Revit и изменяемых DTO.</summary>
internal sealed class ManagerConfigSnapshot(
    ConfigElementKey lintelFamily,
    IEnumerable<ConfigElementKey> lintelTypes,
    IEnumerable<ConfigElementKey> openingFamilies,
    ConfigElementKey phase,
    IEnumerable<KeyValuePair<LintelParameterRole, string>> parameterNames,
    string openingWidthParameterName,
    IEnumerable<PlacementRuleSnapshot> rules,
    double minimalHeightAboveOpeningMm,
    double minimalBearingMm,
    double maximumCornerDistanceMm,
    IEnumerable<StructureTypeSelection> reinforcedConcreteTypes,
    IEnumerable<StructureTypeSelection> steelTypes,
    MatchLimits matchLimits) {
    public ConfigElementKey LintelFamily { get; } = lintelFamily;

    public IReadOnlyList<ConfigElementKey> LintelTypes { get; } = lintelTypes
        .ToList()
        .AsReadOnly();

    public IReadOnlyList<ConfigElementKey> OpeningFamilies { get; } = openingFamilies
        .ToList()
        .AsReadOnly();

    public ConfigElementKey Phase { get; } = phase;

    public IReadOnlyDictionary<LintelParameterRole, string> ParameterNames { get; } =
        new ReadOnlyDictionary<LintelParameterRole, string>(
            parameterNames
                .ToDictionary(pair => pair.Key, pair => pair.Value));

    public string FixationParameterName => ParameterNames[LintelParameterRole.Fixation];
    public string OpeningWidthParameterName { get; } = openingWidthParameterName;

    public IReadOnlyList<PlacementRuleSnapshot> Rules { get; } = rules
        .ToList()
        .AsReadOnly();

    public double MinimalHeightAboveOpeningMm { get; } = minimalHeightAboveOpeningMm;
    public MatchLimits MatchLimits { get; } = matchLimits;
    public double MinimalBearingMm { get; } = minimalBearingMm;
    public double MaximumCornerDistanceMm { get; } = maximumCornerDistanceMm;

    public IReadOnlyList<StructureTypeSelection> ReinforcedConcreteTypes { get; } = reinforcedConcreteTypes
        .ToList()
        .AsReadOnly();

    public IReadOnlyList<StructureTypeSelection> SteelTypes { get; } = steelTypes
        .ToList()
        .AsReadOnly();
}

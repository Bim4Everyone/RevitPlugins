using System.Collections.Generic;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;

using RevitLintelsManager.Models.Rules;

namespace RevitLintelsManager.Models.Configs;

internal class LintelManagerConfig(
    LintelFamilyConfig lintelFamilyConfig,
    OpeningFamilyConfig openingFamilyConfig,
    LintelConfigRule lintelConfigRule,
    RevitParam lintelFixParam,
    double? minimalHeightAboveOpeningMm,
    MatchLimits matchLimits,
    double minimalBearingMm,
    double maximumCornerDistanceMm,
    IReadOnlyList<StructureTypeSelection> reinforcedConcreteTypes,
    IReadOnlyList<StructureTypeSelection> steelTypes,
    IEnumerable<WallType> structureWalls,
    ElementId phaseId) {
    public MatchLimits MatchLimits { get; } = matchLimits;
    public LintelFamilyConfig LintelFamilyConfig { get; } = lintelFamilyConfig;
    public OpeningFamilyConfig OpeningFamilyConfig { get; } = openingFamilyConfig;
    public LintelConfigRule LintelConfigRule { get; } = lintelConfigRule;
    public RevitParam LintelFixParam { get; } = lintelFixParam;
    public double? MinimalHeightAboveOpeningMm { get; } = minimalHeightAboveOpeningMm;
    public double MinimalBearingMm { get; } = minimalBearingMm;
    public double MaximumCornerDistanceMm { get; } = maximumCornerDistanceMm;
    public IReadOnlyList<StructureTypeSelection> ReinforcedConcreteTypes { get; } = reinforcedConcreteTypes;
    public IReadOnlyList<StructureTypeSelection> SteelTypes { get; } = steelTypes;
    public IEnumerable<WallType> StructureWalls { get; } = structureWalls;
    public ElementId PhaseId { get; } = phaseId;
}

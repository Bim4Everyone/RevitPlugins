using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Models.Rules;
using RevitLintelsManager.Models.Settings;
using RevitLintelsManager.Services.Revit;
using RevitLintelsManager.Services.Rules;
using RevitLintelsManager.Services.Settings;

namespace RevitLintelsManager.Services.Configuration;

internal class LintelManagerConfigResolver(ISettingsCatalog repository,
    ILintelConfigRuleResolver ruleResolver, IParamService paramService, SystemPluginConfig systemConfig)
    : ILintelManagerConfigResolver {
    /// <inheritdoc />
    public LintelManagerConfig BuildLintelManagerConfig(LintelManagerSettings settings) {
        if(settings is null) {
            return null;
        }
        var concreteTypes = settings.GetReinforcedConcreteTypes()
            .ToArray();
        var steelTypes = (settings.SteelTypes ?? [])
            .ToArray();
        var catalog = concreteTypes.Length + steelTypes.Length == 0
            ? []
            : repository.GetStructureTypes();
        var typesByKey = catalog
            .ToLookup(type => type.Settings.GetKey());
        var concrete = ResolveStructureTypes(concreteTypes, systemConfig.ReinforcedConcreteCategories, typesByKey);
        var steel = ResolveStructureTypes(steelTypes, systemConfig.SteelCategories, typesByKey);
        var structuralWallIds = concrete
            .Where(type => type.Settings?.IsWallType() == true)
            .Select(type => type.UniqueId)
            .Where(id => id is not null)
            .ToHashSet();
        var lintelFamily = BuildLintelFamilyConfig(settings.LintelFamilySettings);
        var openingFamilies = BuildOpeningFamilyConfig(settings.OpeningFamilySettings);
        var source = ruleResolver.GetLintelConfigRule(settings.LintelConfigRuleName);
        var wallNames = source is null
            ? []
            : repository.WallTypes
                .Select(wall => wall.Name)
                .ToHashSet();
        var config = source is null
            ? null
            : new LintelConfigRule(source.RuleConfigName,
                source.LintelPlaceRules?
                    .Select(rule => new LintelPlaceRule(
                        rule?.LintelPlaceRuleName,
                        rule?.LintelRules?
                            .Select(range => range is null
                                ? null
                                : new LintelRule(
                                    minWidth: range.MinWidth, maxWidth: range.MaxWidth,
                                    wallSupport: range.WallSupport, lintelType: range.LintelType))
                            .ToArray(),
                        wallTypeNames: (settings.LintelWallSettings ?? [])
                            .Where(wallSettings =>
                                wallSettings is not null
                                    && string.Equals(wallSettings.RuleConfigName, source.RuleConfigName,
                                        StringComparison.OrdinalIgnoreCase)
                                    && wallSettings.LintelPlaceRuleName == rule?.LintelPlaceRuleName)
                            .SelectMany(wallSettings => wallSettings.WallTypeNames ?? [])
                            .Where(wallNames.Contains)
                            .ToArray()))
                    .ToArray());
        return new LintelManagerConfig(
            lintelFamilyConfig: lintelFamily,
            openingFamilyConfig: openingFamilies,
            lintelConfigRule: config,
            lintelFixParam: paramService.GetFixParam(lintelFamily, openingFamilies, settings.LintelFixParamName),
            minimalHeightAboveOpeningMm: settings.MinimalHeightAboveOpeningMm,
            matchLimits: new MatchLimits(settings.MatchAlignmentMm, settings.MatchSearchMm),
            minimalBearingMm: settings.MinimalBearingMm ?? systemConfig.DefaultMinimalBearingMm,
            maximumCornerDistanceMm: settings.MaximumCornerDistanceMm
                ?? systemConfig.DefaultMaximumCornerDistanceMm,
            reinforcedConcreteTypes: concrete,
            steelTypes: steel,
            structureWalls: structuralWallIds.Count == 0
                ? []
                : repository.WallTypes
                    .Where(wall => structuralWallIds.Contains(wall.UniqueId))
                    .ToArray(),
            phaseId: repository.ResolvePhaseId(settings.PhaseName));
    }

    /// <inheritdoc />
    public ManagerConfigSnapshot CreateSnapshot(LintelManagerConfig config) {
        var family = config.LintelFamilyConfig;
        var opening = config.OpeningFamilyConfig;
        var wallTypes = repository.WallTypes
            .ToLookup(wall => wall.Name, wall => new ConfigElementKey(wall.UniqueId, wall.Name));
        var parameterNames = new Dictionary<LintelParameterRole, string> {
            [LintelParameterRole.Width] = family.LintelWidth.Name,
            [LintelParameterRole.Thickness] = family.LintelThickness.Name,
            [LintelParameterRole.RightOffset] = family.LintelRightOffset.Name,
            [LintelParameterRole.LeftOffset] = family.LintelLeftOffset.Name,
            [LintelParameterRole.RightCorner] = family.LintelRightCorner.Name,
            [LintelParameterRole.LeftCorner] = family.LintelLeftCorner.Name,
            [LintelParameterRole.RightWelding] = family.LintelRightWelding.Name,
            [LintelParameterRole.LeftWelding] = family.LintelLeftWelding.Name,
            [LintelParameterRole.Fixation] = config.LintelFixParam.Name
        };
        var phase = repository.GetPhaseKey(config.PhaseId);
        return new ManagerConfigSnapshot(
            new ConfigElementKey(family.RevitLintelFamily.Family.UniqueId, family.RevitLintelFamily.Family.Name),
            family.RevitLintelFamily.FamilySymbols
                .Select(type => new ConfigElementKey(type.UniqueId, type.Name)),
            opening.RevitOpeningFamily
                .Select(item => new ConfigElementKey(item.Family.UniqueId, item.Family.Name)),
            phase,
            parameterNames,
            opening.LintelOpeningWidth,
            config.LintelConfigRule.LintelPlaceRules
                .Select(rule => new PlacementRuleSnapshot(
                    (rule.WallTypeNames ?? [])
                        .Select(name => wallTypes[name]
                            .Single()),
                    rule.LintelRules
                        .Select(range => new LintelRuleSnapshot(range.MinWidth, range.MaxWidth,
                            range.WallSupport, range.LintelType)))),
            config.MinimalHeightAboveOpeningMm.Value,
            config.MinimalBearingMm,
            config.MaximumCornerDistanceMm,
            config.ReinforcedConcreteTypes,
            config.SteelTypes,
            config.MatchLimits);
    }

    // Разрешает семейство перемычки и сопоставленные параметры.
    private LintelFamilyConfig BuildLintelFamilyConfig(LintelFamilySettings settings) {
        if(settings is null) {
            return null;
        }
        var family = repository.LintelFamilies
            .FirstOrDefault(item => item.Family.Name == settings.LintelFamily);
        return family is null
            ? null
            : new LintelFamilyConfig(
                revitLintelFamily: family,
                lintelWidth: paramService.GetLintelParam(family, settings.LintelWidth, StorageType.Double),
                lintelThickness: paramService.GetLintelParam(family, settings.LintelThickness, StorageType.Double),
                lintelRightOffset: paramService.GetLintelParam(family, settings.LintelRightOffset, StorageType.Double),
                lintelLeftOffset: paramService.GetLintelParam(family, settings.LintelLeftOffset, StorageType.Double),
                lintelRightCorner: paramService.GetLintelParam(family, settings.LintelRightCorner, StorageType.Integer),
                lintelLeftCorner: paramService.GetLintelParam(family, settings.LintelLeftCorner, StorageType.Integer),
                lintelRightWelding: paramService.GetLintelParam(
                    family, settings.LintelRightWelding, StorageType.Integer),
                lintelLeftWelding: paramService.GetLintelParam(
                    family, settings.LintelLeftWelding, StorageType.Integer));
    }

    // Разрешает сохранённые семейства проёмов, доступные в текущем проекте.
    private OpeningFamilyConfig BuildOpeningFamilyConfig(OpeningFamilySettings settings) {
        var names = (settings?.FamilyNames ?? [])
            .ToHashSet();
        var families = repository.GetOpeningFamilies(names)
            .ToArray();
        return families.Length == 0
            ? null
            : new OpeningFamilyConfig(families, systemConfig.OpeningWidthParamName);
    }

    /// <summary>Разрешает составные ключи в допустимых категориях и пропускает отсутствующие типы.</summary>
    internal static IReadOnlyList<StructureTypeSelection> ResolveStructureTypes(
        IEnumerable<StructureTypeSettings> settings, IEnumerable<BuiltInCategory> categories,
        ILookup<(string Category, string FamilyName, string TypeName), StructureTypeSelection> catalog) {
        var allowed = categories
            .Select(category => category.ToString())
            .ToHashSet();
        var selections = new List<StructureTypeSelection>();
        foreach(var type in settings) {
            if(type is null
                || string.IsNullOrWhiteSpace(type.Category)
                || string.IsNullOrWhiteSpace(type.TypeName)
                || (type.FamilyName is not null
                    && string.IsNullOrWhiteSpace(type.FamilyName))) {
                selections.Add(new StructureTypeSelection(type, StructureTypeResolution.Invalid));
                continue;
            }
            if(!allowed.Contains(type.Category)) {
                selections.Add(new StructureTypeSelection(type, StructureTypeResolution.UnsupportedCategory));
                continue;
            }
            var matches = catalog[type.GetKey()]
                .Take(2)
                .ToArray();
            switch (matches.Length) {
                case 1:
                    selections.Add(matches[0]);
                    break;
                case > 1:
                    selections.Add(new StructureTypeSelection(type, StructureTypeResolution.Ambiguous));
                    break;
            }
        }
        return selections.AsReadOnly();
    }
}

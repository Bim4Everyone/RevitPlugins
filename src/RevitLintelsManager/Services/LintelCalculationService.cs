using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Configuration;
using RevitLintelsManager.Services.Geometry;
using RevitLintelsManager.Services.Rules;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Services;

/// <inheritdoc />
internal sealed class LintelCalculationService : ILintelCalculationService {
    /// <inheritdoc />
    public LintelCalculation Calculate(
        OpeningLintelMatch match,
        (ManagerWallSnapshot Wall, AboveOpeningFacts Above, OpeningBearingFacts Sides) facts,
        LintelFamilyFacts family,
        ManagerConfigSnapshot config) {
        var opening = match.Opening;
        (var wall, var above, var sides) = facts;
        var issues = new List<CalculationIssue>();
        string id = opening.Element.UniqueId;
        if(above?.OpeningId != id) {
            above = null;
        }

        bool hasMatchedLintel = match.Lintel?.Element.UniqueId is not null;
        bool omitLintel = above?.CanSkipLintelDesign(hasMatchedLintel, config.MinimalHeightAboveOpeningMm) == true;
        if(omitLintel && !hasMatchedLintel) {
            return new LintelCalculation(opening, above);
        }

        if(wall?.UniqueId != opening.CutWallUniqueId) {
            wall = null;
        }

        (var rule, var width, var ruleIssue) = PlacementRuleLookup.For(config)
            .Resolve(wall?.TypeUniqueId, opening.WidthMm);
        if(ruleIssue.HasValue) {
            issues.Add(new CalculationIssue(ruleIssue.Value));
        }

        double? thickness = CalculationNumbers.RoundDimension(wall?.WidthMm);
        if(!thickness.HasValue) {
            issues.Add(
                new CalculationIssue(
                    CalculationIssueCode.InvalidDimensions,
                    detail: nameof(ManagerWallSnapshot.WidthMm)));
        }

        bool hasOpeningTop = opening.Geometry?.TopCenter is not null;
        if(hasOpeningTop
           && (opening.HeightMm is not double height
               || !CalculationNumbers.IsFinite(height)
               || height <= 0)) {
            issues.Add(
                new CalculationIssue(
                    CalculationIssueCode.InvalidDimensions,
                    detail: nameof(ManagerOpeningSnapshot.HeightMm)));
        }

        if(sides?.OpeningId != id) {
            sides = null;
        }

        BearingResult left = null;
        BearingResult right = null;
        if(!omitLintel && hasOpeningTop) {
            CheckCentralMasonry(above?.Masonry, config.MinimalHeightAboveOpeningMm, issues);
            if(!LintelManagerConfigValidator.IsValidMinimalBearing(config.MinimalBearingMm)) {
                issues.Add(
                    new CalculationIssue(
                        CalculationIssueCode.InvalidConfiguration,
                        detail: nameof(config.MinimalBearingMm)));
            } else if(!LintelManagerConfigValidator.IsValidMinimalBearing(config.MaximumCornerDistanceMm)) {
                issues.Add(
                    new CalculationIssue(
                        CalculationIssueCode.InvalidConfiguration,
                        detail: nameof(config.MaximumCornerDistanceMm)));
            } else if(rule is not null) {
                (left, right) = CalculateBearings(sides, rule.WallSupport, config, issues);
            }
        }

        bool familyIdentified = family?.FamilyId is not null && family.FamilyId == config.LintelFamily?.UniqueId;
        var type = rule is null
            ? null
            : ResolveType(
                rule,
                config,
                familyIdentified
                    ? family
                    : null,
                issues);
        var target = CalculateTarget(
            opening.Geometry,
            familyIdentified
                ? family.FamilyLeftSign
                : null,
            issues);
        var names = CheckParameters(
            config,
            familyIdentified
                ? family
                : null,
            issues);
        var context = PrepareContext(opening, (config.Phase?.UniqueId, family?.ActiveWorksetId), names, issues);
        return new LintelCalculation(
            config.LintelFamily,
            type,
            width,
            thickness,
            above,
            left,
            right,
            target,
            names,
            context,
            issues);
    }

    /// <inheritdoc />
    public LintelComparison Compare(
        OpeningLintelMatch pair,
        LintelCalculation calculation,
        ManagerConfigSnapshot config) {
        var differences = new List<LintelDifference>();
        var lintel = pair.Lintel;

        void CompareIdentity(string expected, string actual, LintelDifferenceCode mismatch) {
            if(expected is not null
               && actual is not null
               && expected != actual) {
                differences.Add(new LintelDifference(mismatch));
            }
        }

        CompareIdentity(
            calculation?.Family?.UniqueId ?? config.LintelFamily?.UniqueId,
            lintel.Element.FamilyUniqueId,
            LintelDifferenceCode.Family);
        CompareIdentity(calculation?.Type?.UniqueId, lintel.Element.TypeUniqueId, LintelDifferenceCode.Type);
        CompareMetadata(pair, calculation, config, differences);
        ComparePosition(pair, differences);
        CompareParameters(pair, calculation, config, differences);
        switch(pair.LockFacts?.IsLocked) {
            case false:
                differences.Add(new LintelDifference(LintelDifferenceCode.LockMissing));
                break;
            case null:
                differences.Add(new LintelDifference(LintelDifferenceCode.LockUnavailable));
                break;
        }

        return new LintelComparison(differences);
    }

    // Сравнивает независимые идентификаторы уровня и стадий. При отсутствии значения сохраняет неизвестность.
    private static void CompareMetadata(
        OpeningLintelMatch pair,
        LintelCalculation calculation,
        ManagerConfigSnapshot config,
        ICollection<LintelDifference> result) {
        var opening = pair.Opening;
        var lintel = pair.Lintel;

        void Check<T>(T expected, T actual, LintelDifferenceCode mismatch, LintelDifferenceCode unavailable) {
            if(expected is null
               || actual is null) {
                result.Add(new LintelDifference(unavailable));
            } else if(!EqualityComparer<T>.Default.Equals(expected, actual)) {
                result.Add(new LintelDifference(mismatch));
            }
        }

        var target = calculation?.Context;
        Check(
            target?.LevelId ?? opening.LevelUniqueId,
            lintel.LevelUniqueId,
            LintelDifferenceCode.Level,
            LintelDifferenceCode.LevelUnavailable);
        Check(
            target?.CreatedPhaseId ?? config.Phase?.UniqueId,
            lintel.CreatedPhaseUniqueId,
            LintelDifferenceCode.CreatedPhase,
            LintelDifferenceCode.CreatedPhaseUnavailable);
        Check(
            target?.DemolishedPhaseId ?? opening.Element.Information?.Phases?.DemolishedId,
            lintel.Element.Information?.Phases?.DemolishedId,
            LintelDifferenceCode.DemolishedPhase,
            LintelDifferenceCode.DemolishedPhaseUnavailable);
    }

    // Использует измерения поиска пары. Инженерный порог действует только при сравнении положения.
    private static void ComparePosition(OpeningLintelMatch pair, ICollection<LintelDifference> result) {
        var contact = pair.Contacts
            .FirstOrDefault(value => value.OpeningId == pair.Opening.Element.UniqueId
                                     && value.LintelId == pair.Lintel.Element.UniqueId)
            ?.Deviation;
        if(contact is null
           || !CalculationNumbers.IsFinite(contact.Distance)
           || !CalculationNumbers.IsFinite(contact.CenterAngle)
           || !CalculationNumbers.IsFinite(contact.HeightAngle)
           || !CalculationNumbers.IsFinite(contact.LongitudinalAngle)) {
            result.Add(new LintelDifference(LintelDifferenceCode.GeometryUnavailable));
            return;
        }

        double distanceLimit = PluginConfig.SystemPluginConfig.CalculationPositionToleranceMm + PluginConfig.SystemPluginConfig.MatchRoundoffMm;
        double angleLimit = PluginConfig.SystemPluginConfig.MatchAngleToleranceDegrees + PluginConfig.SystemPluginConfig.MatchRoundoffDegrees;
        if(Math.Abs(contact.AlongMm) > distanceLimit) {
            result.Add(new LintelDifference(LintelDifferenceCode.Along));
        }

        if(Math.Abs(contact.AcrossMm) > distanceLimit) {
            result.Add(new LintelDifference(LintelDifferenceCode.Across));
        }

        if(Math.Abs(contact.HeightMm) > distanceLimit) {
            result.Add(new LintelDifference(LintelDifferenceCode.Height));
        }

        if(Math.Max(contact.CenterAngle, Math.Max(contact.LongitudinalAngle, contact.HeightAngle)) > angleLimit) {
            result.Add(new LintelDifference(LintelDifferenceCode.Orientation));
        }
    }

    // Сравнивает параметры с расчётом. Опирание сопоставимо только при подтверждённом совпадении ширины.
    private static void CompareParameters(
        OpeningLintelMatch pair,
        LintelCalculation calculation,
        ManagerConfigSnapshot config,
        ICollection<LintelDifference> result) {
        var lintel = pair.Lintel;
        var values = (calculation?.GetComparableParameters(lintel.Geometry?.Placement) ?? [])
            .ToDictionary(value => value.Role);
        if(calculation?.IsApplicable == true
           && values.Count != calculation.Parameters.Count) {
            result.Add(new LintelDifference(LintelDifferenceCode.SideParametersUnavailable));
        }

        bool widthMatches = CompareLength(
            LintelParameterRole.Width,
            lintel.OpeningWidthMm,
            ManagerCorrection.Width);
        CompareLength(LintelParameterRole.Thickness, lintel.WallThicknessMm, ManagerCorrection.Thickness);
        if(widthMatches) {
            CompareLength(
                LintelParameterRole.LeftOffset,
                lintel.LeftBearingMm,
                ManagerCorrection.Bearing);
            CompareLength(
                LintelParameterRole.RightOffset,
                lintel.RightBearingMm,
                ManagerCorrection.Bearing);
        }

        CompareFlag(LintelParameterRole.LeftCorner, lintel.LeftCorner);
        CompareFlag(LintelParameterRole.RightCorner, lintel.RightCorner);
        var retainedEnds = pair.GetRetainedEnds(calculation);
        if(!retainedEnds.HasFlag(RetainedLintelEnds.Left)) {
            CompareFlag(LintelParameterRole.LeftWelding, lintel.LeftWelding);
        }

        if(!retainedEnds.HasFlag(RetainedLintelEnds.Right)) {
            CompareFlag(LintelParameterRole.RightWelding, lintel.RightWelding);
        }

        bool CompareLength(LintelParameterRole role, double? actual, ManagerCorrection dimension) {
            if(actual is not double length
               || !CalculationNumbers.IsFinite(length)) {
                Add(LintelDifferenceCode.ParameterUnavailable, role);
                return false;
            }

            if(!values.TryGetValue(role, out var value)
               || value.LengthMm is not double expected) {
                return false;
            }

            if(Math.Abs(expected - length)
               <= PluginConfig.SystemPluginConfig.CalculationLengthToleranceMm
               + PluginConfig.SystemPluginConfig.MatchRoundoffMm) {
                return true;
            }

            Add(
                dimension == ManagerCorrection.Width
                    ? LintelDifferenceCode.Width
                    : LintelDifferenceCode.Length,
                role,
                dimension);
            return false;
        }

        void CompareFlag(LintelParameterRole role, int? actual) {
            if(actual is not (0 or 1)) {
                Add(LintelDifferenceCode.ParameterUnavailable, role);
            } else if(values.TryGetValue(role, out var value)
                      && value.YesNo is bool expected
                      && expected != (actual == 1)) {
                Add(LintelDifferenceCode.Flag, role);
            }
        }

        void Add(
            LintelDifferenceCode code,
            LintelParameterRole role,
            ManagerCorrection dimension = ManagerCorrection.None) {
            config.ParameterNames.TryGetValue(role, out string name);
            result.Add(new LintelDifference(code, name ?? role.ToString(), dimension));
        }
    }

    // Проверяет непрерывную кладку именно над верхним центром проёма.
    private static void CheckCentralMasonry(
        CentralMasonry masonry,
        double minimum,
        ICollection<CalculationIssue> issues) {
        if(!CalculationNumbers.IsFinite(minimum)
           || minimum < 0) {
            issues.Add(
                new CalculationIssue(
                    CalculationIssueCode.InvalidConfiguration,
                    detail: nameof(ManagerConfigSnapshot.MinimalHeightAboveOpeningMm)));
        } else if(masonry?.HeightMm is not double height
                  || !CalculationNumbers.IsFinite(height)
                  || height < 0) {
            issues.Add(
                new CalculationIssue(
                    CalculationIssueCode.GeometryUnavailable,
                    detail: masonry?.LimitationKey ?? nameof(AboveOpeningFacts.Masonry)));
        } else if(masonry.IsInsufficientForInstallation(minimum)) {
            issues.Add(new CalculationIssue(CalculationIssueCode.InsufficientCentralMasonry));
        }
    }

    // Метод рассчитывает опирание слева и справа по общему правилу.
    private static (BearingResult Left, BearingResult Right) CalculateBearings(
        OpeningBearingFacts sides,
        double ruleMm,
        ManagerConfigSnapshot config,
        ICollection<CalculationIssue> issues) {
        return (CalculateBearing(BearingSide.Left, sides?.Left, (ruleMm, config), issues),
            CalculateBearing(BearingSide.Right, sides?.Right, (ruleMm, config), issues));
    }

    // Ограничивает фактическую длину правилом и независимо определяет крепление одной стороны.
    private static BearingResult CalculateBearing(
        BearingSide side,
        SideBearingFacts facts,
        (double RuleMm, ManagerConfigSnapshot Config) rule,
        ICollection<CalculationIssue> issues) {
        (var ruleMm, var config) = rule;
        if(facts?.AvailableFeet is not double availableFeet
           || facts.Side != side
           || !CalculationNumbers.IsFinite(availableFeet)
           || availableFeet < 0) {
            issues.Add(new CalculationIssue(CalculationIssueCode.GeometryUnavailable, side, facts?.LimitationKey));
            return null;
        }

        double available = RevitGeometry.ToMillimeters(availableFeet);
        double limited = Math.Min(available, ruleMm);
        double rounded = CalculationNumbers.FloorBearing(limited, availableFeet, ruleMm, facts.RoundoffFeet);
        var contact = facts.RuleMm == ruleMm
            ? facts.Contact
            : BearingContact.Unavailable;
        // Расстояние до грани сравнивается до округления размера семейства. Равенство входит в диапазон уголка.
        bool withinCornerDistance = availableFeet
                                    <= RevitGeometry.ToInternalLength(config.MaximumCornerDistanceMm)
                                    + facts.RoundoffFeet;
        bool? corner = null;
        bool? welding = null;
        if(contact == BearingContact.Unavailable
           || (contact == BearingContact.Ambiguous && withinCornerDistance)) {
            issues.Add(
                new CalculationIssue(
                    contact == BearingContact.Ambiguous
                        ? CalculationIssueCode.GeometryAmbiguous
                        : CalculationIssueCode.GeometryUnavailable,
                    side,
                    facts.LimitationKey));
        } else if(withinCornerDistance && contact is BearingContact.Concrete or BearingContact.Steel) {
            corner = true;
            welding = contact == BearingContact.Steel;
        } else if(rounded < config.MinimalBearingMm) {
            issues.Add(new CalculationIssue(CalculationIssueCode.InsufficientSideMasonry, side));
            issues.Add(new CalculationIssue(CalculationIssueCode.NoEligibleAttachment, side));
        } else {
            corner = welding = false;
        }

        return new BearingResult(side, available, rounded, config.MinimalBearingMm, contact, corner, welding);
    }

    // Разрешает имя типа только в настроенном семействе и проверяет его доступность в текущей модели.
    private static ConfigElementKey ResolveType(
        LintelRuleSnapshot rule,
        ManagerConfigSnapshot config,
        LintelFamilyFacts family,
        ICollection<CalculationIssue> issues) {
        var matches = config.LintelTypes
            .Where(type => type.Name == rule.LintelType)
            .Take(2)
            .ToArray();
        if(matches.Length == 1
           && family?.TypeIds
               .Contains(matches[0].UniqueId)
           == true) {
            return matches[0];
        }

        issues.Add(
            new CalculationIssue(
                matches.Length > 1 || string.IsNullOrWhiteSpace(rule.LintelType)
                    ? CalculationIssueCode.InvalidConfiguration
                    : CalculationIssueCode.LintelTypeUnavailable,
                detail: rule.LintelType));
        return null;
    }

    // Использует измеренные плоскости проёма, когда положение начала и стороны семейства подтверждены.
    private static LintelTarget CalculateTarget(
        GeometryFacts geometry,
        int? familyLeftSign,
        ICollection<CalculationIssue> issues) {
        var cut = geometry?.Cut;
        var planes = cut?.TargetPlanes;
        if(cut is null) {
            issues.Add(
                new CalculationIssue(CalculationIssueCode.OpeningCutUnavailable, detail: geometry?.LimitationKey));
        } else if(planes is null
                  || geometry.Wall is null
                  || !CalculationNumbers.IsFinite(cut.Width)
                  || !CalculationNumbers.IsFinite(cut.Height)
                  || cut.Width <= 0
                  || cut.Height <= 0
                  || !IsFinite(planes.Center)
                  || !HasWallAxes(planes, geometry.Wall)) {
            issues.Add(
                new CalculationIssue(
                    CalculationIssueCode.GeometryUnavailable,
                    detail: geometry?.LimitationKey ?? nameof(GeometryFacts.Cut)));
            planes = null;
        }

        if(familyLeftSign is not (-1 or 1)) {
            issues.Add(new CalculationIssue(CalculationIssueCode.FamilySemanticsUnavailable));
            return null;
        }

        return planes is null
            ? null
            : new LintelTarget(planes, familyLeftSign.Value);
    }

    // Требует правую горизонтальную систему стены и направленную вверх ось высоты.
    private static bool HasWallAxes(AlignmentPlanes planes, WallFrame wall) {
        double epsilon = PluginConfig.SystemPluginConfig.CoordinateRoundoffFactor;
        var along = planes.CenterNormal;
        var normal = planes.LongitudinalNormal;
        var up = planes.HeightNormal;
        return Math.Abs(along.X * along.X + along.Y * along.Y - 1) <= epsilon
               && along.Z == 0
               && normal.X == -along.Y
               && normal.Y == along.X
               && normal.Z == 0
               && up.X == 0
               && up.Y == 0
               && up.Z == 1
               && along.X == wall.Along.X
               && along.Y == wall.Along.Y;
    }

    // Проверяет координаты независимо от API Revit.
    private static bool IsFinite(GeometryPoint point) {
        return CalculationNumbers.IsFinite(point.X)
               && CalculationNumbers.IsFinite(point.Y)
               && CalculationNumbers.IsFinite(point.Z);
    }

    // Запрещает повторное назначение одного параметра разным ролям и возвращает проверенные имена.
    private static IReadOnlyDictionary<LintelParameterRole, string> CheckParameters(
        ManagerConfigSnapshot config,
        LintelFamilyFacts family,
        ICollection<CalculationIssue> issues) {
        var names = new Dictionary<LintelParameterRole, string>();
        var duplicateNames = LintelParameterSpec.All
            .Where(spec => config.ParameterNames.ContainsKey(spec.Role))
            .Select(spec => config.ParameterNames[spec.Role])
            .GroupBy(name => name, StringComparer.Ordinal)
            .Where(group => group
                                .Count()
                            > 1)
            .Select(group => group.Key)
            .ToHashSet();
        foreach(var spec in LintelParameterSpec.All) {
            config.ParameterNames.TryGetValue(spec.Role, out string name);
            var state = LintelParameterState.Unavailable;
            if(string.IsNullOrWhiteSpace(name)) {
                state = LintelParameterState.Missing;
            } else if(duplicateNames.Contains(name)) {
                state = LintelParameterState.Ambiguous;
            } else if(family?.Parameters.TryGetValue(spec.Role, out var fact) == true
                      && fact.Name == name) {
                state = fact.State;
            }

            if(state == LintelParameterState.Writable) {
                names.Add(spec.Role, name);
            } else {
                issues.Add(
                    new CalculationIssue(
                        CalculationIssueCode.ParameterUnavailable,
                        detail: string.IsNullOrWhiteSpace(name)
                            ? spec.Role.ToString()
                            : name));
            }
        }

        return names;
    }

    // Фиксирует уровень и снос проёма, стадию из настроек, активный набор и значение фиксации.
    private static LintelPlacementContext PrepareContext(
        ManagerOpeningSnapshot opening,
        (string PhaseId, long? WorksetId) placement,
        IReadOnlyDictionary<LintelParameterRole, string> names,
        ICollection<CalculationIssue> issues) {
        if(string.IsNullOrEmpty(opening.LevelUniqueId)
           || string.IsNullOrEmpty(placement.PhaseId)
           || opening.Element.Information?.Phases?.DemolishedId is not long demolished
           || placement.WorksetId is not long workset) {
            issues.Add(new CalculationIssue(CalculationIssueCode.InvalidPlacementContext));
            return null;
        }

        var fixation = names.TryGetValue(LintelParameterRole.Fixation, out string name)
            ? new LintelParameterValue(LintelParameterRole.Fixation, name, LintelParameterKind.YesNo, null, false)
            : null;
        return new LintelPlacementContext(opening.LevelUniqueId, placement.PhaseId, demolished, workset, fixation);
    }
}

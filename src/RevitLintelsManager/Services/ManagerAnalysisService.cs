using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Services;

/// <summary>Назначает предупреждения и действия менеджера по независимым снимкам.</summary>
internal sealed class ManagerAnalysisService(ILintelCalculationService calculationService) : IManagerAnalysisService {
    /// <inheritdoc />
    public ManagerAnalyzedRow Analyze(
        Guid documentToken,
        OpeningLintelMatch match,
        LintelCalculation calculation,
        ManagerConfigSnapshot config) {
        var opening = match.Opening;
        var lintel = match.Lintel;
        var openingInfo = opening?.Element.Information;
        var lintelInfo = lintel?.Element.Information;
        bool isFixed = openingInfo?.IsFixed == true || lintelInfo?.IsFixed == true;
        var openingDiagnostics = new List<ManagerDiagnostic>();
        var lintelDiagnostics = new List<ManagerDiagnostic>();
        var rowDiagnostics = new List<ManagerDiagnostic>();
        bool blocked = AddRestrictions(opening?.Element, lintel?.Element, openingDiagnostics, lintelDiagnostics);
        AddCalculationDiagnostics(opening, calculation, openingDiagnostics);
        bool isPair = IsPair(match);
        bool unneededLintel = isPair
                             && match.Conflict == OpeningConflict.None
                             && opening.Geometry?.Cut is not null
                             && calculation?.Above?.LimitingStructure is not null;
        bool lintelNotRequired = calculation?.LintelNotRequired == true
                                 && lintel is null
                                 && (match.State == MatchState.NoCandidate
                                     || (match.State == MatchState.Incomplete
                                         && match.Contacts.Count == 0
                                         && calculation.Above.LimitingStructure is not null));
        if(lintelNotRequired || (isPair && calculation?.Above?.LimitingStructure is not null)) {
            rowDiagnostics.Add(GetOmissionReason(calculation.Above, config.MinimalHeightAboveOpeningMm));
        }

        if(!lintelNotRequired) {
            bool hasOpeningContext = lintel is null && AddOpeningContext(calculation, rowDiagnostics);
            var diagnostics = isPair && match.Conflict == OpeningConflict.IntersectingCuts
                ? openingDiagnostics
                : rowDiagnostics;
            AddMatchDiagnostic(match, hasOpeningContext, diagnostics);
        }

        var comparison = isPair && !unneededLintel
            ? calculationService.Compare(match, calculation, config)
            : null;
        if(comparison is not null) {
            lintelDiagnostics.AddRange(
                comparison.Differences
                    .Select(difference => Diagnostic($"Compare.{difference.Code}", difference.Parameter)));
        }

        var allowed = new List<ManagerAction>();
        var defaultAction = blocked
            ? ManagerAction.Skip
            : unneededLintel
                ? ManagerAction.Delete
                : AddLintelActions(match, (calculation, comparison), allowed);
        if(lintel is not null
           && !blocked) {
            allowed.Add(ManagerAction.Delete);
        }

        allowed.Add(
            isFixed
                ? ManagerAction.ClearFixation
                : ManagerAction.SetFixation);
        allowed.Add(ManagerAction.Skip);
        bool unresolvedMatch = !lintelNotRequired && !isPair && match.State != MatchState.NoCandidate;
        var matchStatus = (Unresolved: unresolvedMatch, IsFixed: isFixed);
        var openingStatus = opening is null && match.Conflict != OpeningConflict.None
            ? ManagerElementStatus.MultipleOpenings
            : ElementStatus(opening?.Element, openingDiagnostics, matchStatus);
        var lintelStatus = lintelNotRequired || (unneededLintel && !blocked)
            ? ManagerElementStatus.LintelNotRequired
            : lintel is null && match.Conflict != OpeningConflict.None
                ? ManagerElementStatus.OpeningConflict
                : ElementStatus(lintel?.Element, lintelDiagnostics, matchStatus, lintelInfo?.IsInGroup);
        var left = opening is null
            ? null
            : new ManagerElementPresentation(
                opening.Element.TypeName,
                openingStatus,
                openingInfo,
                openingDiagnostics,
                opening.WidthMm,
                opening.HeightMm);
        var right = lintel is null
            ? null
            : new ManagerElementPresentation(
                lintel.Element.TypeName,
                lintelStatus,
                lintelInfo,
                lintelDiagnostics,
                lintel.OpeningWidthMm,
                thicknessMm: lintel.WallThicknessMm);
        var key = new ManagerItemKey(documentToken, opening?.Element.UniqueId, lintel?.Element.UniqueId);
        var groupKey = new ManagerGroupKey(
            opening?.Element.TypeUniqueId,
            lintel?.Element.TypeUniqueId,
            openingStatus,
            lintelStatus,
            lintelInfo?.IsFixed);
        var snapshot = new ManagerItemSnapshot(
            key,
            groupKey,
            rowDiagnostics,
            allowed,
            defaultAction,
            comparison?.Corrections ?? ManagerCorrection.None);
        return new ManagerAnalyzedRow(snapshot, left, right, match, comparison);
    }

    // Учитывает только взаимно однозначное сопоставление из анализа всего исходного документа.
    private static bool IsPair(OpeningLintelMatch match) {
        return match.Opening is not null
               && match.Lintel is not null
               && match.State is MatchState.Confirmed or MatchState.Shifted;
    }

    // Фиксация, недоступность признака и группа модели ограничивают операции с перемычкой.
    private static bool AddRestrictions(
        ManagerFamilySnapshot opening,
        ManagerFamilySnapshot lintel,
        ICollection<ManagerDiagnostic> openingDiagnostics,
        ICollection<ManagerDiagnostic> lintelDiagnostics) {
        bool prohibited = AddFixationDiagnostic(opening, openingDiagnostics);
        prohibited |= AddFixationDiagnostic(lintel, lintelDiagnostics);
        if(lintel is not null
           && lintel.Information?.IsInGroup != false) {
            lintelDiagnostics.Add(
                Diagnostic(
                    lintel.Information?.IsInGroup == true
                        ? "Grouped"
                        : "GroupUnavailable"));
            prohibited = true;
        }

        return prohibited;
    }

    // Сохраняет отдельное предупреждение о фиксации на каждой стороне.
    private static bool AddFixationDiagnostic(
        ManagerFamilySnapshot element,
        ICollection<ManagerDiagnostic> diagnostics) {
        if(element is null
           || element.Information?.IsFixed == false) {
            return false;
        }

        diagnostics.Add(
            Diagnostic(
                element.Information?.IsFixed == true
                    ? "Fixed"
                    : "FixUnavailable"));
        return true;
    }

    // Показывает причины подбора с обеих сторон.
    private static void AddCalculationDiagnostics(
        ManagerOpeningSnapshot opening,
        LintelCalculation calculation,
        ICollection<ManagerDiagnostic> diagnostics) {
        if(opening is null) {
            return;
        }

        if(calculation is null) {
            diagnostics.Add(Diagnostic("CalculationUnavailable"));
            return;
        }

        foreach(var issue in calculation.Issues) {
            if(issue.Code == CalculationIssueCode.OpeningCutUnavailable) {
                diagnostics.Add(Diagnostic(GetOpeningCutDiagnostic(opening.Geometry)));
            } else if(issue.Side is BearingSide side
                      && issue.Code == CalculationIssueCode.GeometryAmbiguous) {
                diagnostics.Add(Diagnostic($"Calculation.ContactAmbiguous.{side}"));
            } else if(issue.Side is BearingSide bearingSide
                      && issue.Code == CalculationIssueCode.GeometryUnavailable) {
                diagnostics.Add(Diagnostic($"Calculation.SideGeometryUnavailable.{bearingSide}"));
            } else {
                string suffix = issue.Side.HasValue
                    ? $".{issue.Side}"
                    : string.Empty;
                diagnostics.Add(
                    Diagnostic(
                        $"Calculation.{issue.Code}{suffix}",
                        issue.Code == CalculationIssueCode.ParameterUnavailable
                            ? issue.Detail
                            : null));
            }
        }
    }

    // Объясняет отсутствие перемычки по ближайшей конструкции или по измеренной высоте кладки.
    private static ManagerDiagnostic GetOmissionReason(AboveOpeningFacts above, double minimumMm) {
        string code;
        string[] arguments = [];
        if(above.LimitingStructure is { } nearest) {
            code = GetUpperStructureDiagnosticCode(nearest);
        } else if(above.Masonry.HasMaterial == false) {
            code = "NoMasonryAbove";
        } else {
            code = "MasonryBelowInstallationThreshold";
            arguments = [
                above.Masonry.HeightMm.Value.ToString("0.##", CultureInfo.CurrentCulture),
                minimumMm.ToString("0.##", CultureInfo.CurrentCulture)
            ];
        }

        return new ManagerDiagnostic($"Manager.Diagnostic.{code}", arguments, true);
    }

    // Уточняет категорию конструкции по её материалу и сохраняет указание на связанную модель.
    private static string GetUpperStructureDiagnosticCode(UpperStructureHit hit) {
        if(hit.IsSlab) {
            return hit.IsLinked
                ? "LinkedSlabAbove"
                : "SlabAbove";
        }

        return hit.Material == UpperStructureMaterial.Unknown
            ? $"Upper.{hit.Category}"
            : $"Upper.{hit.Material}.{hit.Category}";
    }

    // Показывает подтверждённые причины в предупреждении пустого поля перемычки.
    private static bool AddOpeningContext(LintelCalculation calculation, ICollection<ManagerDiagnostic> diagnostics) {
        if(calculation is null) {
            return false;
        }

        int previousCount = diagnostics.Count;
        if(calculation.Issues
           .Any(issue => issue.Code == CalculationIssueCode.InsufficientCentralMasonry)) {
            var above = calculation.Above;
            if(above?.Masonry?.Intervals?.Count == 0) {
                diagnostics.Add(
                    Diagnostic(
                        above.Upper?.State == UpperStructureState.Absent
                            ? "NoMasonryOrUpperStructure"
                            : "NoMasonryAbove"));
            } else {
                diagnostics.Add(Diagnostic("Calculation.InsufficientCentralMasonry"));
            }

            var nearest = above?.Upper?.Nearest;
            if(nearest?.Count == 1
               && nearest[0].IsSlab) {
                diagnostics.Add(Diagnostic(GetUpperStructureDiagnosticCode(nearest[0])));
            } else if(above?.Upper?.State == UpperStructureState.Unavailable) {
                diagnostics.Add(Diagnostic("UpperStructureUnavailable"));
            }
        }

        foreach(var bearing in new[] { calculation.Left, calculation.Right }) {
            if(bearing is { Contact: BearingContact.None, AvailableMm: 0 }) {
                diagnostics.Add(Diagnostic($"NoBearing.{bearing.Side}"));
            } else if(bearing is { Corner: false }
                      && bearing.BearingMm < bearing.MinimumMm) {
                diagnostics.Add(Diagnostic($"Calculation.InsufficientSideMasonry.{bearing.Side}"));
            }
        }

        return diagnostics.Count > previousCount;
    }

    // Отличает отсутствие второго элемента от поиска с неподтверждённым вырезом или кандидатами.
    private static void AddMatchDiagnostic(
        OpeningLintelMatch match,
        bool hasOpeningContext,
        ICollection<ManagerDiagnostic> diagnostics) {
        string conflictCode = match.Conflict switch {
            OpeningConflict.IntersectingCuts => "OpeningCutConflict",
            OpeningConflict.CompetingOpenings => "CompetingOpenings",
            _ => null
        };
        if(conflictCode is not null) {
            diagnostics.Add(Diagnostic(conflictCode));
            return;
        }

        if(IsPair(match)) {
            return;
        }

        var geometry = match.Opening?.Geometry;
        bool openCut = geometry is { Cut: null } && match.LimitationKey == geometry.LimitationKey;
        if(hasOpeningContext && (match.State == MatchState.NoCandidate || (openCut && geometry.OpenTop.HasValue))) {
            return;
        }

        string code = match.State switch {
            MatchState.NoCandidate when match.Lintel is null => "LintelMissing",
            MatchState.NoCandidate => "OpeningMissing",
            MatchState.Ambiguous => "MatchAmbiguous",
            MatchState.OneWay => "MatchOneWay",
            MatchState.Incomplete when openCut => GetOpeningCutDiagnostic(geometry),
            _ => "MatchIncomplete"
        };
        diagnostics.Add(Diagnostic(code));
    }

    // Указывает причину, когда торец стены обрезает вырез.
    private static string GetOpeningCutDiagnostic(GeometryFacts geometry) {
        return geometry?.CutClippedAtWallEnd == true
            ? "OpeningCutClippedAtWallEnd"
            : "OpeningCutUnavailable";
    }

    // Добавляет допустимые операции над перемычкой и выбирает действие по умолчанию.
    private static ManagerAction AddLintelActions(
        OpeningLintelMatch match,
        (LintelCalculation Calculation, LintelComparison Comparison) analysis,
        List<ManagerAction> allowed) {
        (var calculation, var comparison) = analysis;
        if(IsPair(match)
           && match.Opening.Geometry?.Cut is null) {
            return ManagerAction.Skip;
        }

        if(match.State == MatchState.NoCandidate
           && match.Opening is null
           && match.Lintel is not null) {
            return ManagerAction.Delete;
        }

        bool canLock = comparison is { PositionKnown: true, RequiresPositionCorrection: false, LockMissing: true };
        if(calculation?.IsApplicable != true) {
            if(canLock) {
                allowed.Add(ManagerAction.Lock);
            }

            return ManagerAction.Skip;
        }

        if(match.State == MatchState.NoCandidate
           && match.Opening is not null
           && match.Lintel is null) {
            allowed.Add(ManagerAction.Install);
            return ManagerAction.Install;
        }

        if(comparison?.PositionKnown != true) {
            return ManagerAction.Skip;
        }

        allowed.Add(ManagerAction.Replace);

        if(comparison.RequiresCorrection) {
            allowed.Add(ManagerAction.Correct);
        }

        if(canLock) {
            allowed.Add(ManagerAction.Lock);
        }

        return comparison.RequiresCorrection
            ? ManagerAction.Correct
            : comparison.RequiresReplacement
                ? ManagerAction.Replace
                : canLock
                    ? ManagerAction.Lock
                    : ManagerAction.Skip;
    }

    // Основной статус учитывает блокировки, сохраняя все дополнительные предупреждения.
    private static ManagerElementStatus ElementStatus(
        ManagerFamilySnapshot element,
        IReadOnlyCollection<ManagerDiagnostic> diagnostics,
        (bool Unresolved, bool IsFixed) matchStatus,
        bool? grouped = null) {
        if(element is null) {
            return matchStatus.Unresolved
                ? ManagerElementStatus.Warning
                : ManagerElementStatus.Missing;
        }

        if(matchStatus.IsFixed) {
            return ManagerElementStatus.Fixed;
        }

        if(grouped == true) {
            return ManagerElementStatus.Grouped;
        }

        return diagnostics.Count > 0 || matchStatus.Unresolved
            ? ManagerElementStatus.Warning
            : ManagerElementStatus.Correct;
    }

    // Материализует код и аргумент для существующего механизма локализации.
    private static ManagerDiagnostic Diagnostic(string code, string parameter = null) {
        return new ManagerDiagnostic(
            $"Manager.Diagnostic.{code}",
            parameter is null
                ? []
                : [parameter]);
    }
}

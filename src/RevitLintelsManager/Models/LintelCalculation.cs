using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Models;

/// <summary>Расчётное положение и параметры для установки, замены и сравнения.</summary>
internal sealed class LintelCalculation(
    ConfigElementKey family,
    ConfigElementKey type,
    double? widthMm,
    double? thicknessMm,
    AboveOpeningFacts above,
    BearingResult left,
    BearingResult right,
    LintelTarget target,
    IReadOnlyDictionary<LintelParameterRole, string> parameterNames,
    LintelPlacementContext context,
    IEnumerable<CalculationIssue> issues) {
    private readonly double? _thicknessMm = thicknessMm;
    private readonly double? _widthMm = widthMm;

    /// <summary>Сохраняет причину отсутствия перемычки, когда подбор для пустого проёма не нужен.</summary>
    public LintelCalculation(ManagerOpeningSnapshot opening, AboveOpeningFacts above)
        : this(
            null,
            null,
            opening.WidthMm,
            null,
            above,
            null,
            null,
            null,
            null,
            null,
            []) {
        LintelNotRequired = true;
    }

    public ConfigElementKey Family { get; } = family;
    public ConfigElementKey Type { get; } = type;
    public AboveOpeningFacts Above { get; } = above;
    public BearingResult Left { get; } = left;
    public BearingResult Right { get; } = right;
    public LintelTarget Target { get; } = target;

    public IReadOnlyList<LintelParameterValue> Parameters { get; } = PrepareParameters(
        parameterNames,
        (widthMm, thicknessMm),
        (left, right),
        target?.FamilyLeftAtTarget);

    public LintelPlacementContext Context { get; } = context;

    public IReadOnlyList<CalculationIssue> Issues { get; } = issues
        .ToList()
        .AsReadOnly();

    public bool LintelNotRequired { get; } = above?.LimitingStructure is not null;
    public bool IsApplicable => !LintelNotRequired && Issues.Count == 0;

    /// <summary>Проецирует тот же расчёт на стороны подтверждённого положения этого семейства.</summary>
    /// <param name="placement">Положение экземпляра выбранного семейства.</param>
    /// <returns>Доступные значения в системе экземпляра либо пустой список при неопределённых осях.</returns>
    public IReadOnlyList<LintelParameterValue> GetParametersFor(AlignmentPlanes placement) {
        var physical = Target?.GetPhysicalLeft(placement);
        return IsApplicable && physical.HasValue ? GetParametersForSide(physical) : [];
    }

    /// <summary>Возвращает подтверждённые эталонные значения для ориентации существующей перемычки.</summary>
    public IReadOnlyList<LintelParameterValue> GetComparableParameters(AlignmentPlanes placement) {
        return GetParametersForSide(Target?.GetPhysicalLeft(placement));
    }

    // Использует измеренные стороны для фактической ориентации или уже подготовленные значения установки.
    private IReadOnlyList<LintelParameterValue> GetParametersForSide(BearingSide? physicalLeft) {
        return physicalLeft == Target?.FamilyLeftAtTarget
            ? Parameters
            : PrepareParameters(parameterNames, (_widthMm, _thicknessMm), (Left, Right), physicalLeft);
    }

    // Каждой роли семейства назначает значение с того конца, в который она попадает в модели.
    private static IReadOnlyList<LintelParameterValue> PrepareParameters(
        IReadOnlyDictionary<LintelParameterRole, string> names,
        (double? Width, double? Thickness) dimensions,
        (BearingResult Left, BearingResult Right) bearings,
        BearingSide? physicalLeft) {
        var familyLeft = physicalLeft switch {
            BearingSide.Left => bearings.Left,
            BearingSide.Right => bearings.Right,
            _ => null
        };
        var familyRight = physicalLeft switch {
            BearingSide.Left => bearings.Right,
            BearingSide.Right => bearings.Left,
            _ => null
        };
        var result = new List<LintelParameterValue>();
        foreach(var spec in LintelParameterSpec.All) {
            if(names is null
               || !names.TryGetValue(spec.Role, out string name)) {
                continue;
            }

            var side = spec.FamilySide == BearingSide.Left ? familyLeft : familyRight;
            (double? length, bool? flag) = spec.Role switch {
                LintelParameterRole.Width => (dimensions.Width, (bool?) null),
                LintelParameterRole.Thickness => (dimensions.Thickness, null),
                LintelParameterRole.LeftOffset or LintelParameterRole.RightOffset =>
                    (side?.BearingMm, null),
                LintelParameterRole.LeftCorner or LintelParameterRole.RightCorner =>
                    (null, side?.Corner),
                LintelParameterRole.LeftWelding or LintelParameterRole.RightWelding =>
                    (null, side?.Welding),
                _ => (null, null)
            };
            if(length.HasValue
               || flag.HasValue) {
                result.Add(new LintelParameterValue(spec.Role, name, spec.Kind, length, flag));
            }
        }

        return result.AsReadOnly();
    }
}

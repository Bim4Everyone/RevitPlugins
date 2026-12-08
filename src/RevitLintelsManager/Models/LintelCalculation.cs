using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Models;

/// <summary>Расчётное положение и параметры для установки, замены и сравнения.</summary>
internal sealed class LintelCalculation(
    ConfigElementKey family, ConfigElementKey type, double? widthMm, double? thicknessMm,
    AboveOpeningFacts above, BearingResult left, BearingResult right,
    LintelTarget target, IReadOnlyDictionary<string, string> parameterNames, LintelPlacementContext context,
    IEnumerable<CalculationIssue> issues) {
    /// <summary>Сохраняет причину отсутствия перемычки, когда подбор для пустого проёма не нужен.</summary>
    public LintelCalculation(ManagerOpeningSnapshot opening, AboveOpeningFacts above)
        : this(family: null, type: null, widthMm: opening.WidthMm, thicknessMm: null, above: above,
            left: null, right: null, target: null, parameterNames: null, context: null,
            issues: []) {
        LintelNotRequired = true;
    }

    public ConfigElementKey Family { get; } = family;
    public ConfigElementKey Type { get; } = type;
    public double? WidthMm { get; } = widthMm;
    public double? ThicknessMm { get; } = thicknessMm;
    public AboveOpeningFacts Above { get; } = above;
    public BearingResult Left { get; } = left;
    public BearingResult Right { get; } = right;
    public LintelTarget Target { get; } = target;
    public IReadOnlyList<LintelParameterValue> Parameters { get; } = PrepareParameters(parameterNames, widthMm,
        thicknessMm, left, right, target?.FamilyLeftAtTarget);
    public LintelPlacementContext Context { get; } = context;
    public IReadOnlyList<CalculationIssue> Issues { get; } = issues.ToList().AsReadOnly();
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
        return physicalLeft == Target?.FamilyLeftAtTarget ? Parameters
            : PrepareParameters(parameterNames, WidthMm, ThicknessMm, Left, Right, physicalLeft);
    }

    // Каждой роли семейства назначает значение с того конца, в который она попадает в модели.
    private static IReadOnlyList<LintelParameterValue> PrepareParameters(IReadOnlyDictionary<string, string> names,
        double? width, double? thickness, BearingResult left, BearingResult right, BearingSide? physicalLeft) {
        var familyLeft = physicalLeft == BearingSide.Left ? left : physicalLeft == BearingSide.Right ? right : null;
        var familyRight = physicalLeft == BearingSide.Left ? right : physicalLeft == BearingSide.Right ? left : null;
        var result = new List<LintelParameterValue>();
        foreach(var spec in LintelParameterSpec.All) {
            if(names is null || !names.TryGetValue(spec.Key, out string name)) {
                continue;
            }
            var side = spec.FamilySide == BearingSide.Left ? familyLeft : familyRight;
            var (length, flag) = spec.Key switch {
                nameof(LintelFamilyConfig.LintelWidth) => (width, (bool?) null),
                nameof(LintelFamilyConfig.LintelThickness) => (thickness, null),
                nameof(LintelFamilyConfig.LintelLeftOffset) or nameof(LintelFamilyConfig.LintelRightOffset) =>
                    (side?.BearingMm, null),
                nameof(LintelFamilyConfig.LintelLeftCorner) or nameof(LintelFamilyConfig.LintelRightCorner) =>
                    (null, side?.Corner),
                nameof(LintelFamilyConfig.LintelLeftWelding) or nameof(LintelFamilyConfig.LintelRightWelding) =>
                    (null, side?.Welding),
                _ => ((double?) null, null)
            };
            if(length.HasValue || flag.HasValue) {
                result.Add(new LintelParameterValue(spec.Key, name, spec.Kind, length, flag));
            }
        }
        return result.AsReadOnly();
    }
}

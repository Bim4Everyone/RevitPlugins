using System;
using System.Collections.Generic;

using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Geometry;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Материал стен вдоль центральной вертикали. Неизвестные значения сохраняются как null.</summary>
internal sealed class CentralMasonry(
    IReadOnlyList<MaterialInterval> intervals,
    double roundoffFeet,
    string limitationKey = null) : ContinuousMaterial(intervals, roundoffFeet, limitationKey) {
    private readonly double _roundoffMm = Math.Max(
        PluginConfig.SystemPluginConfig.MatchRoundoffMm,
        RevitGeometry.ToMillimeters(roundoffFeet));

    public double? HeightMm => LengthMm;

    /// <summary>Подтверждает отсутствие кладки или её высоту ниже порога установки.</summary>
    public bool IsInsufficientForInstallation(double minimum) {
        return CalculationNumbers.IsFinite(minimum)
               && minimum >= 0
               && HeightMm is { } height and >= 0
               && (height == 0
                   || height + _roundoffMm < minimum);
    }
}

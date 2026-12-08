using System;
using System.Collections.Generic;

using RevitLintelsManager.Services.Geometry;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Непрерывный начальный участок вдоль заданного направления.</summary>
internal class ContinuousMaterial {
    /// <summary>Проверяет непрерывный начальный участок упорядоченных интервалов материала стены.</summary>
    public ContinuousMaterial(IReadOnlyList<MaterialInterval> intervals, double minimumMm, double roundoffFeet,
        string limitation = null, Func<double, double, bool> canBridgeGap = null) {
        MinimumMm = minimumMm;
        Limitation = limitation;
        Intervals = intervals;
        if(intervals is null) {
            return;
        }
        double length = 0;
        foreach(var interval in intervals) {
            if(interval.Start > length + roundoffFeet && canBridgeGap?.Invoke(length, interval.Start) != true) {
                break;
            }
            length = Math.Max(length, interval.End);
        }
        LengthFeet = length;
        LengthMm = RevitGeometry.ToMillimeters(length);
        HasMaterial = length > 0;
        MeetsMinimum = HasMaterial.Value
            && RevitGeometry.ToMillimeters(length + roundoffFeet) >= minimumMm;
    }

    public double MinimumMm { get; }
    public double? LengthFeet { get; }
    public double? LengthMm { get; }
    public bool? HasMaterial { get; }
    public bool? MeetsMinimum { get; }
    public IReadOnlyList<MaterialInterval> Intervals { get; }
    public string Limitation { get; }
}

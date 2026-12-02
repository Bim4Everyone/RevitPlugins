using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitUnmodelingMep.Models.Unmodeling;

/// <summary>
/// Задает точность округления итоговой суммы.
/// </summary>
internal enum RoundingPrecision {
    None,
    Hundredths,
    Tenths,
    Units,
    Tens
}

/// <summary>
/// Суммирует исходные значения и округляет только итог вверх с заданной точностью.
/// </summary>
internal static class CalculationTotals {
    public static double SumAndRoundUp(IEnumerable<double> values, bool roundToInteger = false) {
        return SumAndRoundUp(values, roundToInteger ? RoundingPrecision.Units : RoundingPrecision.Hundredths);
    }

    public static double SumAndRoundUp(IEnumerable<double> values, RoundingPrecision precision) {
        if(precision == RoundingPrecision.None) {
            return values.Sum();
        }

        decimal step = precision switch {
            RoundingPrecision.Tenths => 0.1m,
            RoundingPrecision.Units => 1m,
            RoundingPrecision.Tens => 10m,
            _ => 0.01m
        };
        decimal total = values.Sum(value => (decimal) value);
        return (double) (Math.Ceiling(total / step) * step);
    }
}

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
/// Суммирует исходные значения и округляет итог вверх с заданной точностью.
/// В режиме без округления обрезает итог до двух знаков после запятой.
/// </summary>
internal static class CalculationTotals {
    public static double SumAndRoundUp(IEnumerable<double> values, RoundingPrecision precision) {
        // Переводим значения в decimal, чтобы погрешность double у границы сотой
        // не дала лишнюю сотую при округлении вверх или не потеряла ее при обрезании.
        decimal total = values.Sum(value => (decimal) value);
        if(precision == RoundingPrecision.None) {
            return (double) (Math.Truncate(total * 100m) / 100m);
        }

        decimal step = precision switch {
            RoundingPrecision.Tenths => 0.1m,
            RoundingPrecision.Units => 1m,
            RoundingPrecision.Tens => 10m,
            _ => 0.01m
        };
        return (double) (Math.Ceiling(total / step) * step);
    }
}

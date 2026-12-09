using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitLintelsManager.Struct;

/// <summary>Дистанции от начала направленного конечного отрезка во внутренних единицах Revit.</summary>
internal readonly struct MaterialInterval(double start, double end) {
    public double Start { get; } = start;
    public double End { get; } = end;

    /// <summary>Объединяет только перекрывающиеся или соприкасающиеся интервалы без округления зазоров.</summary>
    public static IReadOnlyList<MaterialInterval> Union(IEnumerable<MaterialInterval> intervals) {
        var result = new List<MaterialInterval>();
        foreach(var next in intervals
                    .OrderBy(item => item.Start)) {
            int last = result.Count - 1;
            if(last < 0
               || next.Start > result[last].End) {
                result.Add(next);
            } else {
                result[last] = new MaterialInterval(result[last].Start, Math.Max(next.End, result[last].End));
            }
        }

        return result.AsReadOnly();
    }
}

namespace RevitAirCalc.Models;

/// <summary>Хранит итог и упорядоченные строки расчёта одной системы воздуховодов.</summary>
/// <param name="systemName">Название системы в Revit.</param>
/// <param name="density">Плотность воздуха в кг/м³.</param>
/// <param name="rows">Расчётные строки после группировки по участкам.</param>
/// <param name="total">Суммарные потери без запаса, Па.</param>
/// <param name="errors">Количество ошибок, зафиксированных при расчёте КМС.</param>
internal sealed class CalculationReport(string systemName, double density, IReadOnlyList<ReportRow> rows,
    double total, int errors) {
    public string SystemName { get; } = systemName;
    public double Density { get; } = density;
    public IReadOnlyList<ReportRow> Rows { get; } = rows;
    public double Total { get; } = total;
    public int FailedCount { get; } = Math.Max(errors, rows.Count(row => !row.Loss.HasValue));
}

/// <summary>Строка расчёта с исходными величинами и идентификаторами элементов.</summary>
/// <param name="nameKey">Ключ локализованного названия элемента или расчётного случая.</param>
/// <param name="nameSuffix">Уточнение названия по размерам, углу, типоразмеру или марке.</param>
/// <param name="area">Живое сечение, м².</param>
/// <param name="flow">Расход, м³/ч.</param>
/// <param name="velocity">Скорость, м/с.</param>
/// <param name="coefficient">Безразмерный КМС, если для строки он применим.</param>
internal sealed class ReportRow(string nameKey, string nameSuffix = "", double? area = null,
    double? flow = null, double? velocity = null, double? coefficient = null) {
    public int Section { get; set; }
    public string NameKey { get; } = nameKey;
    public string NameSuffix { get; } = nameSuffix;
    public List<long> ElementIds { get; } = [];
    public Dictionary<long, ElementCalculation> Details { get; } = [];
    public double? Length { get; set; }
    public double? Area { get; } = area;
    public double? Flow { get; } = flow;
    public double? Velocity { get; } = velocity;
    public double? Coefficient { get; } = coefficient;
    public double? Loss { get; set; }
    public double? Cumulative { get; set; }
}

/// <summary>Детализация расчёта одного исходного элемента.</summary>
/// <param name="sourceKey">Ключ подписи источника потерь или сообщения об ошибке.</param>
/// <param name="formula">Текст формулы, если потери рассчитаны по ней.</param>
/// <param name="substitution">Подставленные величины и вычисленный результат.</param>
internal sealed class ElementCalculation(string sourceKey, string? formula = null, string? substitution = null) {
    public string SourceKey { get; } = sourceKey;
    public string? Formula { get; } = formula;
    public string? Substitution { get; } = substitution;
}

namespace RevitAirCalc.Models;

/// <summary>Хранит итог и упорядоченные строки расчёта одной системы воздуховодов.</summary>
/// <param name="systemName">Название системы в Revit.</param>
/// <param name="density">Плотность воздуха в кг/м³.</param>
/// <param name="rows">Расчётные строки после группировки по участкам.</param>
/// <param name="total">Суммарные потери без запаса, Па.</param>
/// <param name="elementLosses">Потери по ID до объединения строк. Для повторных сегментов хранится сумма.</param>
internal sealed class CalculationReport(string systemName, double density, IReadOnlyList<ReportRow> rows,
    double total, IReadOnlyDictionary<long, double> elementLosses) {
    public string SystemName { get; } = systemName;
    public double Density { get; } = density;
    public IReadOnlyList<ReportRow> Rows { get; } = rows;
    public double Total { get; } = total;
    public IReadOnlyDictionary<long, double> ElementLosses { get; } = elementLosses;
    public int FailedCount { get; } = rows.Count(row => !row.Loss.HasValue);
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
    public Dictionary<long, ElementReportDetails> Details { get; } = [];
    public double? Length { get; set; }
    public double? Area { get; } = area;
    public double? Flow { get; } = flow;
    public double? Velocity { get; } = velocity;
    public double? Coefficient { get; } = coefficient;
    public double? Loss { get; set; }
    public double? Cumulative { get; set; }

    /// <summary>Формирует название строки и помечает элементы, для которых потери неизвестны.</summary>
    public string GetDisplayName(Func<string, string> text) {
        string name = (text(NameKey) + " " + NameSuffix).TrimEnd();
        return Loss.HasValue ? name : text("NotCalculated") + " · " + name;
    }
}

/// <summary>Разделяет результаты расчёта отдельного элемента по назначению.</summary>
/// <param name="pressure">Потери давления, их источник или сообщение об ошибке расчёта.</param>
/// <param name="velocity">Формула средней скорости, если площадь сечения известна.</param>
/// <param name="coefficient">Формула или таблица внутреннего расчёта КМС, если она применялась.</param>
/// <param name="specifiedCoefficient">КМС из параметра Revit, если он использован.</param>
/// <param name="usedCoefficient">КМС строки, в том числе при отсутствии отдельной формулы его получения.</param>
internal sealed class ElementReportDetails(ElementCalculation pressure, ElementCalculation? velocity = null,
    ElementCalculation? coefficient = null,
    ElementCalculation? specifiedCoefficient = null, double? usedCoefficient = null) {
    public ElementCalculation Pressure { get; } = pressure;
    public ElementCalculation? Velocity { get; } = velocity;
    public ElementCalculation? Coefficient { get; } = coefficient;
    public ElementCalculation? SpecifiedCoefficient { get; } = specifiedCoefficient;
    public double? UsedCoefficient { get; } = usedCoefficient;
}

/// <summary>Отдельный шаг расчёта исходного элемента.</summary>
/// <param name="sourceKey">Ключ подписи источника потерь или сообщения об ошибке.</param>
/// <param name="formula">Текст формулы, если потери рассчитаны по ней.</param>
/// <param name="substitution">Подставленные величины и результат с возможностью локализации чисел.</param>
/// <param name="lookup">Таблица подбора с выбранной ячейкой, если шаг использует таблицу.</param>
/// <param name="variables">Обозначения и значения, использованные в этом шаге расчёта.</param>
internal sealed class ElementCalculation(string sourceKey, string? formula = null,
    FormattableString? substitution = null, CoefficientLookup? lookup = null,
    IReadOnlyList<CalculationVariable>? variables = null) {
    public string SourceKey { get; } = sourceKey;
    public string? Formula { get; } = formula;
    public FormattableString? Substitution { get; } = substitution;
    public CoefficientLookup? Lookup { get; } = lookup;
    public IReadOnlyList<CalculationVariable> Variables { get; } = variables ?? [];
}

/// <summary>Обозначение из формулы, связанное с величиной и локализованным пояснением.</summary>
/// <param name="symbol">Обозначение в формуле или таблице.</param>
/// <param name="descriptionKey">Ключ пояснения в ресурсах отчёта.</param>
/// <param name="value">Величина в расчётных единицах. Для напечатанной в обозначении константы не задаётся.</param>
/// <param name="unitKey">Ключ единицы измерения. У безразмерных величин отсутствует.</param>
internal sealed class CalculationVariable(string symbol, string descriptionKey, double? value = null, string? unitKey = null) {
    public string Symbol { get; } = symbol;
    public string DescriptionKey { get; } = descriptionKey;
    public double? Value { get; } = value;
    public string? UnitKey { get; } = unitKey;
}

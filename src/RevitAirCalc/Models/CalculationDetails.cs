using System.Globalization;
using System.Text.RegularExpressions;

namespace RevitAirCalc.Models;

/// <summary>Подготавливает один блок детализации и ячейки таблицы для отчёта и Excel.</summary>
internal sealed class CalculationDetail {
    private const string ValueFormat = "0.###";
    private static readonly Regex DecimalPoint = new(@"(?<=\d)\.(?=\d)");

    /// <summary>Локализует подписи, подстановку и обозначения. Переносит координаты выбранной ячейки в таблицу.</summary>
    /// <param name="step">Шаг расчёта со значениями, полученными из модели.</param>
    /// <param name="text">Получение локализованных подписей.</param>
    /// <param name="culture">Культура вывода чисел.</param>
    /// <param name="caption">Дополнительная подпись источника или сообщение об ошибке.</param>
    public CalculationDetail(ElementCalculation step, Func<string, string> text, CultureInfo culture,
        string? caption = null) {
        Caption = caption;
        FormulaLabel = text("Formula");
        SubstitutionLabel = text("Substitution");
        LookupTableLabel = text("LookupTable");
        VariablesLabel = text("Variables");
        Formula = LocalizeExpression(step.Formula, culture);
        if(HasFormula || step.Variables.Count == 0) {
            Substitution = LocalizeExpression(step.Substitution?.ToString(new SubstitutionFormatter(culture)), culture);
        }
        Variables = step.Variables.Select(variable => FormatVariable(variable, text, culture)).ToArray();
        if(step.Lookup is not { } lookup) {
            return;
        }
        bool hasRowAxis = lookup.RowAxis.Length > 0;
        ColumnCount = lookup.Columns.Count + (hasRowAxis ? 1 : 0);
        var cells = new List<LookupCell>();
        if(hasRowAxis) {
            cells.Add(new LookupCell(lookup.RowAxis + " / " + lookup.ColumnAxis, true));
        }
        for(int column = 0; column < lookup.Columns.Count; column++) {
            string interval = FormatInterval(lookup.Columns, column, culture);
            cells.Add(new LookupCell(hasRowAxis ? interval : lookup.ColumnAxis + " " + interval, true));
        }
        var rowLimits = lookup.Rows.Select(row => row.Limit).ToArray();
        for(int row = 0; row < lookup.Rows.Count; row++) {
            if(hasRowAxis) {
                cells.Add(new LookupCell(FormatInterval(rowLimits, row, culture), true));
            }
            for(int column = 0; column < lookup.Columns.Count; column++) {
                var value = lookup.Rows[row].Values[column];
                cells.Add(new LookupCell(value.ToString(ValueFormat, culture),
                    isSelected: row == lookup.SelectedRow && column == lookup.SelectedColumn));
            }
        }
        Cells = cells;
    }

    public string? Caption { get; }
    public bool HasCaption => !string.IsNullOrEmpty(Caption);
    public string FormulaLabel { get; }
    public string SubstitutionLabel { get; }
    public string LookupTableLabel { get; }
    public string VariablesLabel { get; }
    public string? Formula { get; }
    public string? Substitution { get; }
    public bool HasFormula => !string.IsNullOrEmpty(Formula);
    public bool HasSubstitution => !string.IsNullOrEmpty(Substitution);
    public bool HasExpression => HasFormula || HasSubstitution;
    public bool HasLookup => Cells.Count > 0;
    public bool HasVariables => Variables.Count > 0;
    public bool HasVariablesLabel => HasFormula && HasVariables;
    public int ColumnCount { get; }
    public IReadOnlyList<LookupCell> Cells { get; } = [];
    public IReadOnlyList<string> Variables { get; }

    /// <summary>Приводит разделитель в числовых константах выражения к языку отчёта.</summary>
    private static string? LocalizeExpression(string? expression, CultureInfo culture) =>
        expression is null ? null : DecimalPoint.Replace(expression, culture.NumberFormat.NumberDecimalSeparator);

    /// <summary>Формирует строку с обозначением, значением, единицей измерения и пояснением.</summary>
    private static string FormatVariable(CalculationVariable variable, Func<string, string> text, CultureInfo culture) {
        string value = variable.Value is double number ? " = " + number.ToString(ValueFormat, culture) : "";
        string unit = variable.UnitKey is string key ? " " + text(key) : "";
        return variable.Symbol + value + unit + " — " + text(variable.DescriptionKey);
    }

    /// <summary>Форматирует интервал с открытым началом и включённой верхней границей.</summary>
    /// <param name="limits">Верхние границы диапазонов.</param>
    /// <param name="index">Индекс диапазона.</param>
    /// <param name="culture">Культура вывода чисел.</param>
    /// <returns>Границы в форме неравенства или интервала.</returns>
    private static string FormatInterval(IReadOnlyList<double> limits, int index, CultureInfo culture) {
        string upper = limits[index].ToString(ValueFormat, culture);
        if(index == 0) {
            return "≤ " + upper;
        }
        string lower = limits[index - 1].ToString(ValueFormat, culture);
        return double.IsPositiveInfinity(limits[index]) ? "> " + lower : "(" + lower + " … " + upper + "]";
    }

    /// <summary>Округляет числовые аргументы подстановки для окна отчёта и Excel.</summary>
    private sealed class SubstitutionFormatter(CultureInfo culture) : IFormatProvider, ICustomFormatter {
        /// <summary>Предоставляет форматирование аргументов и настройки числовой культуры.</summary>
        public object? GetFormat(Type? formatType) =>
            formatType == typeof(ICustomFormatter) ? this : culture.GetFormat(formatType);

        /// <summary>Форматирует расчётные числа с точностью до трёх знаков после разделителя.</summary>
        public string Format(string? format, object? arg, IFormatProvider? formatProvider) =>
            arg is double number ? number.ToString(ValueFormat, culture)
                : arg is IFormattable value ? value.ToString(format, culture) : arg?.ToString() ?? "";
    }

    /// <summary>Подпись, заголовок или выделенная ячейка таблицы КМС.</summary>
    /// <param name="text">Отображаемый текст.</param>
    /// <param name="isHeader">Признак заголовка строки или столбца.</param>
    /// <param name="isSelected">Признак фактически использованной ячейки.</param>
    internal sealed class LookupCell(string text, bool isHeader = false, bool isSelected = false) {
        public string Text { get; } = text;
        public bool IsHeader { get; } = isHeader;
        public bool IsSelected { get; } = isSelected;
    }
}

/// <summary>Группа шагов одного расчёта в блоке детализации.</summary>
internal sealed class CalculationDetailGroup(string title, IReadOnlyList<CalculationDetail> steps) {
    public string Title { get; } = title;
    public IReadOnlyList<CalculationDetail> Steps { get; } = steps;

    /// <summary>Собирает применимые группы в порядке «КМС, потери давления, скорость».</summary>
    /// <param name="row">Строка отчёта, в том числе объединённая.</param>
    /// <param name="elementId">Идентификатор исходного элемента.</param>
    /// <param name="text">Получение локализованных подписей.</param>
    /// <param name="culture">Культура отображения чисел и названий.</param>
    public static IReadOnlyList<CalculationDetailGroup> Create(ReportRow row, long elementId,
        Func<string, string> text, CultureInfo culture) {
        if(!row.Details.TryGetValue(elementId, out var details)) {
            return [];
        }
        var groups = new List<CalculationDetailGroup>();
        var coefficientSteps = new List<CalculationDetail>();
        if(details.SpecifiedCoefficient is { } specified) {
            coefficientSteps.Add(new CalculationDetail(specified, text, culture, text(specified.SourceKey)));
        }
        if(details.Coefficient is { } calculated) {
            string? caption = details.SpecifiedCoefficient is null ? null : text("ReferenceCoefficient");
            coefficientSteps.Add(new CalculationDetail(calculated, text, culture, caption));
        }
        if(coefficientSteps.Count == 0 && details.UsedCoefficient is double coefficient) {
            var used = new ElementCalculation("Coefficient", variables: [new("ζ", "VariableCoefficient", coefficient)]);
            coefficientSteps.Add(new CalculationDetail(used, text, culture));
        }
        if(coefficientSteps.Count > 0) {
            groups.Add(new CalculationDetailGroup(
                string.Format(culture, text("CoefficientDetailsHeading"), row.GetDisplayName(text)), coefficientSteps));
        }
        var pressure = details.Pressure;
        bool byCoefficient = pressure.Formula is not null;
        groups.Add(new CalculationDetailGroup(text(byCoefficient ? "PressureByCoefficientHeading" : "PressureDetailsHeading"), [
            new CalculationDetail(pressure, text, culture, byCoefficient ? null : text(pressure.SourceKey))
        ]));
        if(details.Velocity is { } velocity) {
            groups.Add(new CalculationDetailGroup(text("SpeedDetailsHeading"), [
                new CalculationDetail(velocity, text, culture)
            ]));
        }
        return groups;
    }
}

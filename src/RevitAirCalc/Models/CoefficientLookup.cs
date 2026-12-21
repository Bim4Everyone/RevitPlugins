namespace RevitAirCalc.Models;

/// <summary>Таблица КМС и координаты ячейки, выбранной во время расчёта.</summary>
/// <param name="rowAxis">Обозначение величины по строкам. Пустая строка означает таблицу с одной строкой.</param>
/// <param name="columnAxis">Обозначение величины по столбцам.</param>
/// <param name="rows">Включительные верхние границы строк и их коэффициенты.</param>
/// <param name="columns">Включительные верхние границы столбцов.</param>
/// <param name="selectedRow">Индекс выбранной строки.</param>
/// <param name="selectedColumn">Индекс выбранного столбца или −1, если ни один диапазон не подошёл.</param>
internal sealed class CoefficientLookup(string rowAxis, string columnAxis,
    IReadOnlyList<(double Limit, double[] Values)> rows, IReadOnlyList<double> columns,
    int selectedRow, int selectedColumn) {
    public string RowAxis { get; } = rowAxis;
    public string ColumnAxis { get; } = columnAxis;
    public IReadOnlyList<(double Limit, double[] Values)> Rows { get; } = rows;
    public IReadOnlyList<double> Columns { get; } = columns;
    public int SelectedRow { get; } = selectedRow;
    public int SelectedColumn { get; } = selectedColumn;
    public double Value => SelectedColumn < 0 ? 0 : Rows[SelectedRow].Values[SelectedColumn];
}

using System.Globalization;
using System.IO;

using ClosedXML.Excel;

namespace RevitAirCalc.Models;

internal sealed class ExcelExporter {
    /// <summary>
    /// Сохраняет числовые результаты и детализацию на отдельных листах книги XLSX.
    /// </summary>
    /// <param name="path">Полный путь к выходной книге.</param>
    /// <param name="report">Результат расчёта по диктующему пути.</param>
    /// <param name="text">Получение перевода заголовков и подписей.</param>
    /// <param name="culture">Культура форматирования текста в книге.</param>
    public void Save(string path, CalculationReport report, Func<string, string> text, CultureInfo culture) {
        using var workbook = new XLWorkbook();
        var summary = workbook.Worksheets.Add(text("ReportSheet"));
        var details = workbook.Worksheets.Add(text("DetailsSheet"));
        summary.Cell(1, 1).Value = report.SystemName;
        summary.Cell(2, 1).Value = string.Format(culture, text("Density"), report.Density);
        summary.Cell(3, 1).Value = text("Total");
        summary.Cell(3, 2).Value = report.Total;
        summary.Cell(4, 1).Value = text("Reserve");
        summary.Cell(4, 2).Value = report.Total * 1.15;
        summary.Cell(6, 1).InsertData(new[] { new[] { "Section", "Element", "Length", "Area", "Flow", "Velocity",
            "Coefficient", "Loss", "Cumulative", "Id" }.Select(text) });
        details.Cell(1, 1).Value = text("Id");
        details.Cell(1, 2).Value = text("Details");

        int rowIndex = 7;
        int detailIndex = 2;
        foreach(var row in report.Rows) {
            summary.Cell(rowIndex, 1).Value = row.Section;
            summary.Cell(rowIndex, 2).Value = (text(row.NameKey) + " " + row.NameSuffix).TrimEnd();
            SetNumber(summary.Cell(rowIndex, 3), row.Length);
            SetNumber(summary.Cell(rowIndex, 4), row.Area);
            SetNumber(summary.Cell(rowIndex, 5), row.Flow);
            SetNumber(summary.Cell(rowIndex, 6), row.Velocity);
            SetNumber(summary.Cell(rowIndex, 7), row.Coefficient);
            SetNumber(summary.Cell(rowIndex, 8), row.Loss);
            SetNumber(summary.Cell(rowIndex, 9), row.Cumulative);
            summary.Cell(rowIndex++, 10).Value = string.Join(", ", row.ElementIds);
            foreach(var detail in row.Details) {
                details.Cell(detailIndex, 1).Value = detail.Key;
                details.Cell(detailIndex++, 2).Value = string.Join(Environment.NewLine,
                    new[] { text(detail.Value.SourceKey), detail.Value.Formula, detail.Value.Substitution }
                        .Where(value => !string.IsNullOrEmpty(value)));
            }
        }
        summary.Row(6).Style.Font.Bold = true;
        summary.SheetView.FreezeRows(6);
        details.Row(1).Style.Font.Bold = true;
        summary.Columns(1, 10).AdjustToContents(9, 65);
        details.Column(1).Width = 16;
        details.Column(2).Width = 80;
        details.Column(2).Style.Alignment.WrapText = true;
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string temporaryPath = Path.Combine(folder, $".{Guid.NewGuid():N}.xlsx");
        try {
            workbook.SaveAs(temporaryPath);
            if(File.Exists(path)) {
                File.Replace(temporaryPath, path, null);
            } else {
                File.Move(temporaryPath, path);
            }
        } finally {
            if(File.Exists(temporaryPath)) {
                File.Delete(temporaryPath);
            }
        }
    }

    /// <summary>
    /// Записывает число с форматом отчёта. При отсутствии значения оставляет ячейку пустой.
    /// </summary>
    /// <param name="cell">Ячейка книги.</param>
    /// <param name="value">Число или null.</param>
    private static void SetNumber(IXLCell cell, double? value) {
        if(value.HasValue) {
            cell.Value = value.Value;
            cell.Style.NumberFormat.Format = "0.###";
        }
    }
}

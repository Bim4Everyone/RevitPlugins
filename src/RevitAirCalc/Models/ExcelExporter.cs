using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

using ClosedXML.Excel;

using dosymep;

namespace RevitAirCalc.Models;

internal sealed class ExcelExporter {
    private const int DetailColumn = 2;
    private const int DetailLastColumn = 7;
    private const int SummaryLastColumn = 10;

    /// <summary>
    /// Сохраняет числовые результаты и детализацию на отдельных листах книги XLSX.
    /// </summary>
    /// <param name="path">Полный путь к выходной книге.</param>
    /// <param name="report">Результат расчёта по диктующему пути.</param>
    /// <param name="text">Получение перевода заголовков и подписей.</param>
    /// <param name="culture">Культура форматирования текста в книге.</param>
    /// <param name="overwrite">Разрешено ли заменить существующий файл.</param>
    public void Save(string path, CalculationReport report, Func<string, string> text, CultureInfo culture,
        bool overwrite = false) {
        // Немодальный отчёт вызывает экспорт после выхода из команды Revit.
        AppDomain.CurrentDomain.AssemblyResolve += AppDomainExtensions.CurrentDomain_AssemblyResolve;
        try {
            SaveWorkbook(path, report, text, culture, overwrite);
        } finally {
            AppDomain.CurrentDomain.AssemblyResolve -= AppDomainExtensions.CurrentDomain_AssemblyResolve;
        }
    }

    /// <summary>Создаёт книгу после подключения обработчика загрузки библиотек BIM4Everyone.</summary>
    // Компиляция этого метода может потребовать ClosedXML до выполнения его первой инструкции.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SaveWorkbook(string path, CalculationReport report, Func<string, string> text, CultureInfo culture,
        bool overwrite) {
        using var workbook = new XLWorkbook();
        var summary = workbook.Worksheets.Add(text("ReportSheet"));
        var details = workbook.Worksheets.Add(text("DetailsSheet"));
        FormatSummary(summary, report, text, culture);
        details.Cell(1, 1).Value = text("Id");
        WriteDetailLine(details, 1, text("Details"), bold: true);

        int rowIndex = 7;
        int detailIndex = 2;
        int? currentSection = null;
        foreach(var row in report.Rows) {
            if(currentSection != row.Section) {
                WriteSectionHeading(summary, rowIndex++, row.Section, text, culture);
                currentSection = row.Section;
            }
            if(row.Section > 0) {
                summary.Cell(rowIndex, 1).Value = row.Section;
            }
            string elementName = row.GetDisplayName(text);
            summary.Cell(rowIndex, 2).Value = elementName;
            SetNumber(summary.Cell(rowIndex, 3), row.Length);
            SetNumber(summary.Cell(rowIndex, 4), row.Area);
            SetNumber(summary.Cell(rowIndex, 5), row.Flow);
            SetNumber(summary.Cell(rowIndex, 6), row.Velocity);
            SetNumber(summary.Cell(rowIndex, 7), row.Coefficient);
            SetNumber(summary.Cell(rowIndex, 8), row.Loss);
            SetNumber(summary.Cell(rowIndex, 9), row.Cumulative);
            string elementIds = string.Join(", ", row.ElementIds);
            summary.Cell(rowIndex, SummaryLastColumn).Value = elementIds;
            int lineCount = Math.Max(CountTextLines(elementName, 42), CountTextLines(elementIds, 32));
            summary.Row(rowIndex++).Height = Math.Min(409, 16 * lineCount + 2);
            foreach(long elementId in row.ElementIds) {
                var groups = CalculationDetailGroup.Create(row, elementId, text, culture);
                if(groups.Count == 0) {
                    continue;
                }
                details.Cell(detailIndex, 1).Value = elementId.ToString(CultureInfo.InvariantCulture);
                WriteDetailLine(details, detailIndex++, elementName, bold: true);
                foreach(var group in groups) {
                    WriteDetailLine(details, detailIndex++, group.Title, bold: true);
                    foreach(var step in group.Steps) {
                        detailIndex = WriteDetailStep(details, detailIndex, step);
                    }
                }
                detailIndex++;
            }
        }
        details.Row(1).Style.Font.Bold = true;
        details.SheetView.FreezeRows(1);
        details.Column(1).Width = 22;
        details.Columns(DetailColumn, DetailLastColumn).Width = 17;
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string temporaryPath = Path.Combine(folder, $".{Guid.NewGuid():N}.xlsx");
        try {
            workbook.SaveAs(temporaryPath);
            if(overwrite && File.Exists(path)) {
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

    /// <summary>Устанавливает ширину столбцов и оформляет шапку листа расчёта.</summary>
    private static void FormatSummary(IXLWorksheet sheet, CalculationReport report, Func<string, string> text,
        CultureInfo culture) {
        double[] widths = [12, 48, 12, 13, 16, 15, 10, 15, 19, 38];
        for(int column = 1; column <= widths.Length; column++) {
            sheet.Column(column).Width = widths[column - 1];
        }
        sheet.Column(2).Style.Alignment.WrapText = true;
        sheet.Column(SummaryLastColumn).Style.Alignment.WrapText = true;
        sheet.Range(1, 1, 1, 2).Merge().FirstCell().Value = report.SystemName;
        sheet.Range(2, 1, 2, 2).Merge().FirstCell().Value = string.Format(culture, text("Density"), report.Density);
        sheet.Range(3, 1, 3, 2).Merge().FirstCell().Value = text("Total");
        sheet.Range(4, 1, 4, 2).Merge().FirstCell().Value = text("Reserve");
        sheet.Cell(3, 3).Value = report.Total;
        sheet.Cell(4, 3).Value = report.Total * 1.15;
        sheet.Range(3, 3, 4, 3).Style.NumberFormat.Format = "0.00";

        string[] headers = ["Section", "Element", "Length", "Area", "Flow", "Velocity", "Coefficient", "Loss",
            "Cumulative", "Id"];
        sheet.Cell(6, 1).InsertData(new[] { headers.Select(text) });
        var header = sheet.Range(6, 1, 6, SummaryLastColumn);
        header.Style.Font.Bold = true;
        header.Style.Alignment.WrapText = true;
        header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        header.Style.Fill.BackgroundColor = XLColor.LightGray;
        sheet.Row(6).Height = 34;
        sheet.SheetView.FreezeRows(6);
    }

    /// <summary>Выделяет начало участка полосой на всю ширину таблицы.</summary>
    private static void WriteSectionHeading(IXLWorksheet sheet, int row, int section, Func<string, string> text,
        CultureInfo culture) {
        var heading = sheet.Range(row, 1, row, SummaryLastColumn).Merge();
        heading.FirstCell().Value = section > 0
            ? string.Format(culture, text("SectionHeading"), section)
            : text("OutsidePath");
        heading.Style.Font.Bold = true;
        heading.Style.Fill.BackgroundColor = XLColor.LightBlue;
        heading.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Row(row).Height = 21;
    }

    /// <summary>Записывает содержимое одного шага в том же порядке, в котором оно показано в отчёте.</summary>
    private static int WriteDetailStep(IXLWorksheet sheet, int row, CalculationDetail step) {
        if(step.HasCaption) {
            WriteDetailLine(sheet, row++, step.Caption!);
        }
        if(step.HasFormula) {
            WriteDetailLine(sheet, row++, step.FormulaLabel, bold: true);
            WriteDetailLine(sheet, row++, step.Formula!);
        }
        if(step.HasSubstitution) {
            if(step.HasFormula) {
                WriteDetailLine(sheet, row++, step.SubstitutionLabel, bold: true);
            }
            WriteDetailLine(sheet, row++, step.Substitution!);
        }
        if(step.HasVariablesLabel) {
            WriteDetailLine(sheet, row++, step.VariablesLabel, bold: true);
        }
        foreach(string variable in step.Variables) {
            WriteDetailLine(sheet, row++, variable);
        }
        if(step.HasLookup) {
            WriteDetailLine(sheet, row++, step.LookupTableLabel, bold: true);
            WriteLookupTable(sheet, row, step);
            row += step.Cells.Count / step.ColumnCount;
        }
        return row;
    }

    /// <summary>Записывает тексты и выбранную ячейку из той же таблицы КМС, которую показывает отчёт.</summary>
    private static void WriteLookupTable(IXLWorksheet sheet, int row, CalculationDetail step) {
        for(int index = 0; index < step.Cells.Count; index++) {
            var source = step.Cells[index];
            var cell = sheet.Cell(row + index / step.ColumnCount, DetailColumn + index % step.ColumnCount);
            cell.Value = source.Text;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            cell.Style.Font.Bold = source.IsHeader || source.IsSelected;
            if(source.IsSelected) {
                cell.Style.Fill.BackgroundColor = XLColor.LightBlue;
            } else if(source.IsHeader) {
                cell.Style.Fill.BackgroundColor = XLColor.LightGray;
            }
        }
    }

    /// <summary>Записывает переносимый текст на всю ширину блока детализации.</summary>
    private static void WriteDetailLine(IXLWorksheet sheet, int row, string value, bool bold = false) {
        var range = sheet.Range(row, DetailColumn, row, DetailLastColumn).Merge();
        range.FirstCell().Value = value;
        range.Style.Font.Bold = bold;
        range.Style.Alignment.WrapText = true;
        range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        // Excel не подбирает высоту строк автоматически для объединённых ячеек.
        int lineCount = CountTextLines(value, 78);
        sheet.Row(row).Height = Math.Min(409, 16 * lineCount + 2);
    }

    /// <summary>Оценивает количество строк после переноса текста при известной ширине столбца.</summary>
    private static int CountTextLines(string value, int width) =>
        value.Split('\n').Sum(line => Math.Max(1, (line.TrimEnd('\r').Length + width - 1) / width));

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

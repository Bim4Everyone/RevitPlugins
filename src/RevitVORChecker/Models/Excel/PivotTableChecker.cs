using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using RevitVORChecker.Core;
using RevitVORChecker.Models.Findings;

namespace RevitVORChecker.Models.Excel;

/// <summary>
/// Лист «Сводная ВОР»: сводная таблица обновлена и её итог равен сумме листа «Исходная ВОР».
/// </summary>
internal static class PivotTableChecker {
    public static void Check(
        XlsxReader workbook,
        OrderedMap<string, string> sheets,
        string sourceSheet,
        int sourceRowCount,
        double sourceTotal,
        string fileName,
        FindingWriter writer) {

        string pivotSheet = sheets.Keys.FirstOrDefault(name => name.IndexOf("сводн", StringComparison.OrdinalIgnoreCase) >= 0);
        if(pivotSheet == null) {
            writer.Add(fileName + ": нет листа «Сводная ВОР».");
            return;
        }

        CheckPivotCaches(workbook, sourceSheet, sourceRowCount, fileName, writer);

        List<SheetRow> rows = workbook.ReadSheet(sheets[pivotSheet]);

        double? grandTotal = null;
        foreach(SheetRow row in rows) {
            var orderedCells = row.Cells.OrderBy(cell => cell.Key).ToList();
            // Строка «Общий итог»: ищем по любой ячейке, а не только по первой.
            bool hasTotalLabel = orderedCells.Any(cell => ExcelText.Normalize(cell.Value.Text) == "Общий итог");
            if(!hasTotalLabel) continue;

            // Итог — последняя числовая ячейка в строке (столбец может быть любым).
            grandTotal = orderedCells
                .Select(cell => ExcelText.ParseNumber(cell.Value.Text))
                .LastOrDefault(number => number != null);
            break;
        }

        if(grandTotal == null) {
            writer.Add(
                fileName + ": на листе «" + pivotSheet + "» не найдена строка с пометкой «Общий итог» — "
                + "сверка итога сводной с листом «Исходная ВОР» не выполнена. Сверить итог вручную.",
                FindingKinds.Clarify);
            return;
        }

        if(Math.Abs(grandTotal.Value - sourceTotal) > 0.01) {
            writer.Add(
                fileName + ": итог сводной таблицы (" + PythonFormat.GeneralFormat(grandTotal.Value)
                + ") не равен сумме «Количество» листа «Исходная ВОР» ("
                + PythonFormat.GeneralFormat(PythonFormat.Round(sourceTotal, 3))
                + ") — сводная не обновлена или источник неполный.");
        }
    }

    private static void CheckPivotCaches(
        XlsxReader workbook,
        string sourceSheet,
        int sourceRowCount,
        string fileName,
        FindingWriter writer) {

        var cacheParts = workbook.GetEntryNames()
            .Where(name => Regex.IsMatch(name, @"^xl/pivotCache/pivotCacheDefinition\d+\.xml$"));
        foreach(string cachePart in cacheParts) {
            XElement cache = workbook.ReadRequiredPart(cachePart).Root;
            string recordCount = (string) cache.Attribute("recordCount");
            XElement? source = cache.Element(XlsxReader.SpreadsheetNamespace + "cacheSource")
                ?.Element(XlsxReader.SpreadsheetNamespace + "worksheetSource");

            // сводные по другим листам книги не сверяются с «Исходной ВОР»; источник-таблица (без листа) — сверяется
            string cacheSheet = (string) source?.Attribute("sheet");
            if(cacheSheet != null && !string.Equals(cacheSheet.Trim(), sourceSheet.Trim(), StringComparison.OrdinalIgnoreCase)) {
                continue;
            }

            if(recordCount != null && int.Parse(recordCount, CultureInfo.InvariantCulture) != sourceRowCount) {
                writer.Add(
                    fileName + ": сводная таблица не обновлена — в кэше " + recordCount
                    + " строк, на листе «Исходная ВОР» " + sourceRowCount
                    + " строк данных (ПКМ по сводной → «Обновить»).");
            }

            if(source != null && !string.IsNullOrEmpty((string) source.Attribute("ref"))) {
                writer.Add(
                    fileName + ": источник сводной таблицы — " + ((string) source.Attribute("sheet") ?? "?") + "!"
                    + (string) source.Attribute("ref") + "; проверить, что диапазон охватывает все строки.",
                    FindingKinds.Info);
            }
        }
    }
}

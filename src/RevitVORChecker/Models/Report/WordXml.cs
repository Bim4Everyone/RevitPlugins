using System.Text;

namespace RevitVORChecker.Models.Report;

/// <summary>
/// Фрагменты разметки WordprocessingML для реестра.
/// </summary>
internal static class WordXml {
    // Цвет заливки строки заголовка раздела в таблице Word (светло-голубой, Hex DBE5F1).
    private const string _sectionFill = "DBE5F1";
    // Цвет рамок ячеек таблицы (чёрный, Hex 000000).
    private const string _borderColor = "000000";

    public static string Escape(string? text) {
        // Экранирует специальные символы XML для корректной вставки в WordprocessingML:
        // & → &amp;, < → &lt;, > → &gt; (иначе текст сломает структуру XML).
        return (text ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }

    /// <summary>
    /// Генерирует XML-абзац (<w:p>) WordprocessingML.
    /// Переводы строк в тексте (\n) становятся разрывами строк (<w:br/>).
    /// </summary>
    /// <param name="size">Размер шрифта в половинах пункта (20 = 10 пт); 0 — размер по стилю.</param>
    /// <param name="bold">Жирное начертание текста.</param>
    public static string Paragraph(string text, bool bold = false, int size = 0) {
        // Свойства запуска текста (<w:rPr>): жирный шрифт и/или размер.
        string runProperties = "";
        if(bold || size > 0) {
            // <w:b/> — жирный для латиницы, <w:bCs/> — жирный для кириллицы.
            // <w:sz w:val="N"/> — размер шрифта в полупунктах (N=20 соответствует 10 пт).
            runProperties = "<w:rPr>" + (bold ? "<w:b/><w:bCs/>" : "")
                            + (size > 0 ? $"<w:sz w:val=\"{size}\"/><w:szCs w:val=\"{size}\"/>" : "") + "</w:rPr>";
        }

        var runs = new StringBuilder();
        string[] lines = (text ?? "").Split('\n');
        for(int index = 0; index < lines.Length; index++) {
            if(index > 0) {
                // <w:br/> — разрыв строки внутри одного абзаца.
                runs.Append("<w:r>" + runProperties + "<w:br/></w:r>");
            }

            // <w:r> — фрагмент текста (run), <w:t> — само текстовое содержимое.
            // xml:space="preserve" сохраняет пробелы в начале/конце строки.
            runs.Append("<w:r>" + runProperties + "<w:t xml:space=\"preserve\">" + Escape(lines[index]) + "</w:t></w:r>");
        }

        // <w:p> — абзац (параграф) документа Word.
        return "<w:p>" + runs + "</w:p>";
    }

    /// <summary>
    /// Генерирует абзац в формате «Подпись: значение», где подпись — полужирная.
    /// </summary>
    public static string LabeledParagraph(string label, string value) {
        // <w:p> — абзац, <w:r> — run текста, <w:rPr><w:b/><w:bCs/></w:rPr> — полужирный шрифт.
        return "<w:p><w:r><w:rPr><w:b/><w:bCs/></w:rPr><w:t>" + Escape(label) + "</w:t></w:r>"
               + "<w:r><w:t xml:space=\"preserve\">: " + Escape(value) + "</w:t></w:r></w:p>";
    }

    /// <summary>
    /// Начало таблицы (<w:tbl>) с заданными ширинами столбцов в процентах.
    /// </summary>
    public static string TableStart(IEnumerable<int> widths) {
        // Границы таблицы: все стороны單 línea одинарная, толщина 4 (0.5 пт), цвет чёрный.
        string borders = string.Concat(new[] { "top", "left", "bottom", "right", "insideH", "insideV" }
            .Select(side => $"<w:{side} w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"{_borderColor}\"/>"));
        // <w:tblW w:w="5000" w:type="pct"/> — ширина таблицы 5000 твента = 50% от страницы.
        // <w:tblLayout w:type="fixed"/> — фиксированная ширина столбцов.
        // <w:tblCellMar> — отступы внутри ячеек (левый/правый по 115 твента).
        // <w:tblGrid> + <w:gridCol> — определение ширины каждого столбца.
        return "<w:tbl><w:tblPr><w:tblW w:w=\"5000\" w:type=\"pct\"/><w:tblBorders>" + borders + "</w:tblBorders>"
               + "<w:tblLayout w:type=\"fixed\"/><w:tblCellMar><w:left w:w=\"115\" w:type=\"dxa\"/>"
               + "<w:right w:w=\"115\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid>"
               + string.Concat(widths.Select(width => $"<w:gridCol w:w=\"{width * 4}\"/>")) + "</w:tblGrid>";
    }

    /// <summary>
    /// Строка заголовков таблицы (<w:tr> с <w:tblHeader/>), повторяется на каждой странице.
    /// </summary>
    public static string HeaderRow(IEnumerable<string> titles, IEnumerable<int> widths) {
        // Ячейки заголовка: жирный текст, размер 20 полупунктов (10 пт).
        var cells = titles.Zip(widths, (title, width) => Cell(Paragraph(title, bold: true, size: 20), width, null));
        // <w:tblHeader/> — строка повторяется как заголовок на каждой странице при разрыве таблицы.
        // <w:cantSplit/> — строка не разрывается между страницами.
        return "<w:tr><w:trPr><w:tblHeader/><w:cantSplit/></w:trPr>" + string.Concat(cells) + "</w:tr>";
    }

    /// <summary>
    /// Строка заголовка раздела таблицы: заливка цветом, название во втором столбце.
    /// </summary>
    public static string SectionRow(string title, IEnumerable<int> widths) {
        // Заполняет только вторую ячейку (индекс 1) названием раздела, полужирным.
        // Остальные ячейки пустые, но с той же заливкой (_sectionFill = светло-голубой DBE5F1).
        var cells = widths.Select((width, index) =>
            Cell(Paragraph(index == 1 ? title : "", bold: index == 1), width, _sectionFill));
        // <w:cantSplit/> — строка не разрывается между страницами.
        return "<w:tr><w:trPr><w:cantSplit/></w:trPr>" + string.Concat(cells) + "</w:tr>";
    }

    /// <summary>
    /// Строка таблицы: содержимое первых ячеек, остальные пустые.
    /// </summary>
    public static string Row(IList<string> contents, IEnumerable<int> widths) {
        // Берёт содержимое из contents по индексу, остальные ячейки — пустые абзацы.
        var cells = widths.Select((width, index) =>
            Cell(index < contents.Count ? contents[index] : Paragraph(""), width, null));
        return "<w:tr>" + string.Concat(cells) + "</w:tr>";
    }

    /// <summary>
    /// Вложенная таблица расхождений (мелкий шрифт, заголовок с заливкой).
    /// </summary>
    public static string NestedTable(List<string> header, List<List<string>> rows) {
        // Ячейка вложенной таблицы: заголовки — с заливкой EDEDED (светло-серый), текст — шрифт 16 полупунктов (8 пт).
        string Cell(string text, bool isHeader) {
            string shading = isHeader ? "<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"EDEDED\"/>" : "";
            return "<w:tc><w:tcPr>" + shading + "</w:tcPr><w:p><w:pPr><w:spacing w:before=\"0\" w:after=\"0\"/></w:pPr>"
                   + "<w:r><w:rPr>" + (isHeader ? "<w:b/>" : "") + "<w:sz w:val=\"16\"/><w:szCs w:val=\"16\"/></w:rPr>"
                   + "<w:t xml:space=\"preserve\">" + Escape(text) + "</w:t></w:r></w:p></w:tc>";
        }

        // Рамки вложенной таблицы: цвет 808080 (серый), толщина 4.
        string borders = string.Concat(new[] { "top", "left", "bottom", "right", "insideH", "insideV" }
            .Select(side => $"<w:{side} w:val=\"single\" w:sz=\"4\" w:color=\"808080\"/>"));
        // <w:tblLayout w:type="autofit"/> — автоподбор ширины столбцов под содержимое.
        var table = new StringBuilder("<w:tbl><w:tblPr><w:tblW w:w=\"5000\" w:type=\"pct\"/><w:tblBorders>" + borders
                                      + "</w:tblBorders><w:tblLayout w:type=\"autofit\"/></w:tblPr><w:tblGrid>"
                                      + string.Concat(header.Select(_ => "<w:gridCol/>")) + "</w:tblGrid>");
        // Заголовок таблицы с повторением на страницах.
        table.Append("<w:tr><w:trPr><w:tblHeader/></w:trPr>" + string.Concat(header.Select(title => Cell(title, true))) + "</w:tr>");
        // Строки данных.
        foreach(List<string> row in rows) {
            table.Append("<w:tr>" + string.Concat(row.Select(value => Cell(value, false))) + "</w:tr>");
        }

        return table + "</w:tbl>";
    }

    /// <summary>
    /// Абзац с вставленным рисунком PNG (для схемы/диаграммы в реестре).
    /// </summary>
    public static string ImageParagraph(string relationId, int pictureId, long widthEmu, long heightEmu, string name) {
        // <w:drawing><wp:inline> — встроенное изображение в тексте.
        // <wp:extent cx="..." cy="..."/> — размер изображения в единицах EMU (English Metric Units).
        // <wp:docPr id="..." name="..."/> — идентификатор и имя рисунка.
        // <a:blip r:embed="..."/> — ссылка на вложенный файл изображения через relationId.
        // <pic:spPr><a:xfrm> — позиционирование и размер изображения.
        // <a:prstGeom prst="rect"/> — форма изображения (прямоугольник).
        return "<w:p><w:r><w:drawing><wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\">"
               + $"<wp:extent cx=\"{widthEmu}\" cy=\"{heightEmu}\"/><wp:docPr id=\"{pictureId}\" name=\"{name}\"/>"
               + "<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">"
               + $"<pic:pic><pic:nvPicPr><pic:cNvPr id=\"{pictureId}\" name=\"{name}\"/><pic:cNvPicPr/></pic:nvPicPr>"
               + $"<pic:blipFill><a:blip r:embed=\"{relationId}\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>"
               + $"<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{widthEmu}\" cy=\"{heightEmu}\"/></a:xfrm>"
               + "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr></pic:pic>"
               + "</a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>";
    }

    private static string Cell(string content, int width, string? fill) {
        // <w:shd w:fill="..."> — заливка фона ячейки цветом (null = без заливки).
        string shading = fill != null ? $"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{fill}\"/>" : "";
        // <w:tcW w:w="{width}" w:type="pct"/> — ширина ячейки в процентах.
        // <w:vAlign w:val="center"/> — вертикальное выравнивание по центру.
        return $"<w:tc><w:tcPr><w:tcW w:w=\"{width}\" w:type=\"pct\"/>{shading}<w:vAlign w:val=\"center\"/></w:tcPr>"
               + content + "</w:tc>";
    }
}

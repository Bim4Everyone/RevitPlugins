using System.Globalization;
using System.Text.RegularExpressions;

using RevitVORChecker.Core;
using RevitVORChecker.Models.Data;
using RevitVORChecker.Models.Findings;

namespace RevitVORChecker.Models.Checks.Rules;

/// <summary>
/// Разделы 15 и 16: ФОП_ТИП_Тип материала и ФОП_РАЗМ_Толщина_ДЕ.
/// </summary>
internal static class TypeParameterRules {
    /// <summary>
    /// Конструкции, у которых проверяется ФОП_РАЗМ_Толщина_ДЕ.
    /// </summary>
    private static readonly string[] _sizedKeys = {
        "Перекрытие", "Покрытие", "Стена", "Капитель", "ФПлита", "ЛПлощадка", "Рампа", "БПодготовка", "ПСлой",
        "Засыпка", "Парапет", "Подпорная", "Простенок"
    };
    /// <summary>
    /// Конструкции, у которых проверяется ФОП_РАЗМ_Высота Доп_ДЕ.
    /// </summary>
    private static readonly string[] _heightKeys = {
        "Стена", "Пилон", "Парапет", "Балка", "Пилон", "Балка"
    };
    /// <summary>
    /// Конструкции без ФОП_ТИП_Тип материала.
    /// </summary>
    private static readonly string[] _withoutMaterialTypeKeys = { "ПСлой", "Засыпка", "Свая", "Изол", "Термовкладыш" };

    public static void Check(ModelCheckContext context, FindingCollection findings) {
        CheckMaterialType(context, findings);
        CheckSize(context, findings);
        CheckHeight(context, findings);
    }

    private static void CheckMaterialType(ModelCheckContext context, FindingCollection findings) {
        var problems = new GroupedElements();
        var concreteElements = new HashSet<ElementData>(context.ConcreteElements);
        var checkedElements = context.ConcreteElements
            .Concat(context.VorElements.Where(element => !concreteElements.Contains(element)
                                                         && !ModelCheckContext.IsInsulation(element)
                                                         && (element.TypeName.Contains("(ЖБ")
                                                             || element.TypeName.Contains("БПодготовка")
                                                             || element.TypeName.Contains("ЦПР"))))
            .ToList();
        foreach(ElementData element in checkedElements) {
            string typeName = element.TypeName;
            string value = element.GetParameterOrEmpty(ModelCheckContext.MaterialTypeParameter).Trim();
            if(ModelCheckContext.ContainsAny(typeName, _withoutMaterialTypeKeys)) {
                continue;
            }

            if(typeName.Contains("ЦПР")) {
                if(!Regex.IsMatch(value, @"^М\d+$")) {
                    problems.Add(
                        "ФОП_ТИП_Тип материала у ЦПР должен быть М100 / М200 / М300.",
                        "«" + (value.Length > 0 ? value : "пусто") + "»",
                        element);
                }

                continue;
            }

            if(value.Length == 0) {
                problems.Add("ФОП_ТИП_Тип материала не заполнен (плагин «Параметры бетона», вкладка КР).", null, element);
                continue;
            }

            if(!Regex.IsMatch(value, @"^B\d+(\.\d+)?$")) {
                string cyrillicNote = value.StartsWith("В") ? " — первая буква кириллическая «В»" : "";
                problems.Add(
                    "ФОП_ТИП_Тип материала должен быть «B<класс>» с латинской B.",
                    "«" + value + "»" + cyrillicNote,
                    element);
                continue;
            }

            int bracketIndex = typeName.IndexOf('(');
            string typeTail = bracketIndex >= 0 ? typeName.Substring(bracketIndex + 1) : typeName;
            Match concreteClass = Regex.Match(typeTail, @"\b[BВ](\d+(?:[.,]\d+)?)");
            if(concreteClass.Success && concreteClass.Groups[1].Value.Replace(",", ".") != value.Substring(1)) {
                problems.Add(
                    "ФОП_ТИП_Тип материала не совпадает с классом бетона в имени типоразмера.",
                    "«" + value + "», в типе B" + concreteClass.Groups[1].Value,
                    element);
            }
        }

        problems.AddFindings(findings, ReportSections.MaterialType, context.FileName);
    }

    private static void CheckSize(ModelCheckContext context, FindingCollection findings) {
        var problems = new GroupedElements();
        foreach(ElementData element in context.VorElements) {
            string typeName = element.TypeName;
            bool isAssembledLanding = typeName.Contains("ЛПлощадка") && typeName.Contains("Сб");
            if(ModelCheckContext.IsInsulation(element)
               || !ModelCheckContext.ContainsAny(typeName, _sizedKeys)
               || isAssembledLanding) {
                continue;
            }

            string value = element.GetParameterOrEmpty(ModelCheckContext.SizeParameter).Trim();
            if(value.Length == 0) {
                problems.Add("ФОП_РАЗМ_Толщина_ДЕ не заполнен.", null, element);
                continue;
            }

            if(!double.TryParse(value.Replace(",", "."), NumberStyles.Float, PythonFormat.Invariant, out double sizeValue)) {
                problems.Add("ФОП_РАЗМ_Толщина_ДЕ имеет нечисловое значение «" + value + "».", null, element);
                continue;
            }

            double? expectedSize = GetExpectedSizeMm(element, typeName);
            bool isExempt = typeName.Contains("Приям") || typeName.Contains("Перепад") || typeName.Contains("ФПлита");
            if(expectedSize.HasValue && !isExempt && Math.Abs(sizeValue - expectedSize.Value) > 0.01) {
                problems.Add("ФОП_РАЗМ_Толщина_ДЕ не равен толщине конструкции.", "«" + value + "» вместо " + expectedSize.Value.ToString("0", PythonFormat.Invariant) + " мм", element);
            }
        }

        problems.AddFindings(findings, ReportSections.Size, context.FileName);
    }

    private static void CheckHeight(ModelCheckContext context, FindingCollection findings) {
        var problems = new GroupedElements();
        foreach(ElementData element in context.VorElements) {
            string typeName = element.TypeName;

            if(ModelCheckContext.IsInsulation(element)
               || !ModelCheckContext.ContainsAny(typeName, _heightKeys)) {
                continue;
            }

            string value = element.GetParameterOrEmpty(ModelCheckContext.HeightParameter).Trim();
            if(value.Length == 0) {
                problems.Add("ФОП_РАЗМ_Высота_ДЕ не заполнен.", null, element);
                continue;
            }

            if(!double.TryParse(value.Replace(",", "."), NumberStyles.Float, PythonFormat.Invariant, out double heightValue)) {
                problems.Add("ФОП_РАЗМ_Высота_ДЕ имеет нечисловое значение «" + value + "».", null, element);
                continue;
            }

            double? expectedHeight = GetExpectedHeightMm(element, typeName);
            if(expectedHeight.HasValue && Math.Abs(heightValue - expectedHeight.Value) > 0.01) {
                problems.Add("ФОП_РАЗМ_Высота_ДЕ не равен высоте конструкции.", "«" + value + "» вместо " + expectedHeight.Value.ToString("0", PythonFormat.Invariant) + " мм", element);
            }
        }

        problems.AddFindings(findings, ReportSections.Height, context.FileName);
    }

    /// <summary>
    /// Толщина конструкции, мм: из параметра «Толщина» / «Площадка_Толщина» или из имени типа «…-200 (…)».
    /// </summary>
    private static double? GetExpectedSizeMm(ElementData element, string typeName) {
        string? thickness = element.GetParameter("Толщина");
        if(string.IsNullOrEmpty(thickness)) {
            thickness = element.GetParameter("Площадка_Толщина");
        }

        if(!string.IsNullOrEmpty(thickness)) {
            string number = Regex.Replace(thickness, @"[^\d.,]", "").Replace(",", ".");
            bool isNumber = double.TryParse(number, NumberStyles.Float, PythonFormat.Invariant, out double parsed)
                            && Regex.IsMatch(number, @"^\d*\.?\d*$")
                            && number.Count(character => character == '.') <= 1
                            && number != ".";
            if(isNumber) {
                return Math.Round(parsed, MidpointRounding.ToEven);
            }
        }

        Match sizeInName = Regex.Match(typeName, @"-(\d+)(?:[хx×]\d+)?\s*\(");
        return sizeInName.Success ? (double) long.Parse(sizeInName.Groups[1].Value) : null;
    }

    /// <summary>
    /// Высота конструкции, мм: из параметра «Высота» или из имени типа «…-3000 (…)».
    /// </summary>
    private static double? GetExpectedHeightMm(ElementData element, string typeName) {
        string? height = element.GetParameter("Высота");

        if(!string.IsNullOrEmpty(height)) {
            string number = Regex.Replace(height, @"[^\d.,]", "").Replace(",", ".");
            bool isNumber = double.TryParse(number, NumberStyles.Float, PythonFormat.Invariant, out double parsed)
                            && Regex.IsMatch(number, @"^\d*\.?\d*$")
                            && number.Count(character => character == '.') <= 1
                            && number != ".";
            if(isNumber) {
                return Math.Round(parsed, MidpointRounding.ToEven);
            }
        }

        Match heightInName = Regex.Match(typeName, @"-(\d+)(?:[хx×]\d+)?\s*\(");
        return heightInName.Success ? (double) long.Parse(heightInName.Groups[1].Value) : null;
    }
}

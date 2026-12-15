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

            double? expectedSize;
            bool isExempt = typeName.Contains("Приям") || typeName.Contains("Перепад") || typeName.Contains("ФПлита");

            // Для капителей: ожидаемая толщина = толщина капители − толщина плиты перекрытия,
            // с которой она соединена (капитель моделируется до верха плиты).
            if(typeName.Contains("Капитель")) {
                double? capitalThickness = GetElementThicknessMm(element);
                // Если параметр не найден — пробуем вытащить из имени типа «…-500 (…)».
                if(!capitalThickness.HasValue) {
                    Match sizeInName = Regex.Match(typeName, @"-(\d+)(?:[хx×]\d+)?\s*\(");
                    capitalThickness = sizeInName.Success ? (double) long.Parse(sizeInName.Groups[1].Value) : null;
                }
                double? slabThickness = FindConnectedSlabThicknessMm(context, element);
                if(capitalThickness.HasValue && slabThickness.HasValue) {
                    expectedSize = capitalThickness.Value - slabThickness.Value;
                } else if(capitalThickness.HasValue) {
                    expectedSize = capitalThickness.Value;
                } else {
                    expectedSize = GetExpectedSizeMm(element, typeName);
                }
            } else {
                expectedSize = GetExpectedSizeMm(element, typeName);
            }

            if(expectedSize.HasValue && !isExempt && Math.Abs(sizeValue - expectedSize.Value) > 0.01) {
                problems.Add("ФОП_РАЗМ_Толщина_ДЕ не равен толщине конструкции.", "«" + value + "» вместо " + expectedSize.Value.ToString("0", PythonFormat.Invariant) + " мм", element);
            }
        }

        problems.AddFindings(findings, ReportSections.Size, context.FileName);
    }

    /// <summary>
    /// Толщина элемента, мм: из параметра «Толщина» или «Площадка_Толщина».
    /// </summary>
    private static double? GetElementThicknessMm(ElementData element) {
        string? thickness = element.GetParameter("Толщина");
        if(string.IsNullOrEmpty(thickness)) {
            thickness = element.GetParameter("Площадка_Толщина");
        }
        if(string.IsNullOrEmpty(thickness)) {
            return null;
        }
        string number = Regex.Replace(thickness, @"[^\d.,]", "").Replace(",", ".");
        if(!double.TryParse(number, NumberStyles.Float, PythonFormat.Invariant, out double parsed)) {
            return null;
        }
        return Math.Round(parsed, MidpointRounding.ToEven);
    }

    /// <summary>
    /// Толщина плиты перекрытия, соединённой с капиталом, мм.
    /// Ищет по перекрытию/плите, чей бокс пересекается с боксом капителя по XY
    /// и чья верхняя отметка совпадает с верхней отметкой капителя.
    /// </summary>
    private static double? FindConnectedSlabThicknessMm(ModelCheckContext context, ElementData capital) {
        if(capital.BoundingBox == null || capital.BoundingBox.Count < 6) {
            return null;
        }
        double capMinX = capital.BoundingBox[0] ?? 0;
        double capMinY = capital.BoundingBox[1] ?? 0;
        double capMaxX = capital.BoundingBox[3] ?? 0;
        double capMaxY = capital.BoundingBox[4] ?? 0;
        double capTopZ = capital.BoundingBox[5] ?? 0;

        const double toleranceMm = 5.0;

        foreach(ElementData slab in context.Elements) {
            string slabTypeName = slab.TypeName;
            if(!slabTypeName.Contains("Перекрытие") && !slabTypeName.Contains("Плита")) {
                continue;
            }
            if(slab.BoundingBox == null || slab.BoundingBox.Count < 6) {
                continue;
            }
            double slabMinX = slab.BoundingBox[0] ?? 0;
            double slabMinY = slab.BoundingBox[1] ?? 0;
            double slabMaxX = slab.BoundingBox[3] ?? 0;
            double slabMaxY = slab.BoundingBox[4] ?? 0;
            double slabTopZ = slab.BoundingBox[5] ?? 0;

            // Пересечение по XY
            bool xyOverlap = Math.Max(capMinX, slabMinX) < Math.Min(capMaxX, slabMaxX)
                          && Math.Max(capMinY, slabMinY) < Math.Min(capMaxY, slabMaxY);
            if(!xyOverlap) {
                continue;
            }

            // Верхняя отметка капителя ≈ верхней отметке плиты
            if(Math.Abs(capTopZ - slabTopZ) > toleranceMm) {
                continue;
            }

            double? slabThickness = GetElementThicknessMm(slab);
            if(slabThickness.HasValue) {
                return slabThickness.Value;
            }
        }

        return null;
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

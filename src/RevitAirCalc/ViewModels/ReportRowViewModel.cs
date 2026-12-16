using System.Globalization;

using RevitAirCalc.Models;

namespace RevitAirCalc.ViewModels;

internal sealed class ReportRowViewModel {
    /// <summary>
    /// Подготавливает расчётную строку для показа с локализованным названием и числами.
    /// </summary>
    /// <param name="row">Строка расчёта с исходной точностью.</param>
    /// <param name="text">Получение локализованной строки по ключу.</param>
    /// <param name="culture">Культура форматирования чисел.</param>
    public ReportRowViewModel(ReportRow row, Func<string, string> text, CultureInfo culture) {
        Section = row.Section.ToString(culture);
        Name = string.Join(" ", new[] { text(row.NameKey), row.NameSuffix }.Where(value => value.Length > 0));
        Length = Format(row.Length, "0.##", culture);
        Area = Format(row.Area, "0.###", culture);
        Flow = Format(row.Flow, "0", culture);
        Velocity = Format(row.Velocity, "0.###", culture);
        Coefficient = Format(row.Coefficient, "0.###", culture);
        Loss = Format(row.Loss, "0.###", culture);
        Cumulative = Format(row.Cumulative, "0.###", culture);
        IsFailed = !row.Loss.HasValue;
        ElementIds = row.ElementIds;
        Details = row.Details;
    }

    /// <summary>
    /// Создаёт служебную строку заголовка участка.
    /// </summary>
    /// <param name="sectionHeading">Локализованный заголовок с номером участка.</param>
    public ReportRowViewModel(string sectionHeading) {
        Section = sectionHeading;
        IsSection = true;
    }

    public string Section { get; }
    public string? Name { get; }
    public string? Length { get; }
    public string? Area { get; }
    public string? Flow { get; }
    public string? Velocity { get; }
    public string? Coefficient { get; }
    public string? Loss { get; }
    public string? Cumulative { get; }
    public bool IsSection { get; }
    public bool IsFailed { get; }
    public IReadOnlyList<long> ElementIds { get; } = [];
    public IReadOnlyDictionary<long, ElementCalculation> Details { get; } = new Dictionary<long, ElementCalculation>();
    public string IdText => string.Join(", ", ElementIds);

    /// <summary>
    /// Форматирует число для ячейки или показывает дефис при отсутствии значения.
    /// </summary>
    /// <param name="value">Число или null.</param>
    /// <param name="format">Шаблон количества знаков после разделителя.</param>
    /// <param name="culture">Культура десятичного разделителя.</param>
    /// <returns>Строка для отображения в таблице.</returns>
    private static string Format(double? value, string format, CultureInfo culture) =>
        value?.ToString(format, culture) ?? "-";
}

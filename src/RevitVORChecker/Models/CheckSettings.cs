using RevitVORChecker.Models.Project;

namespace RevitVORChecker.Models;

/// <summary>
/// Параметры запуска проверки.
/// </summary>
internal class CheckSettings {
    /// <summary>
    /// Папка с моделями КР и выгрузками ВОР.
    /// </summary>
    public string ModelsFolder { get; set; } = string.Empty;

    /// <summary>
    /// Классификатор видов работ; пусто — найти в папке с моделями.
    /// </summary>
    public string? ClassifierPath { get; set; }

    /// <summary>
    /// Допуск глубины пересечения конструкций, мм.
    /// </summary>
    public double ClashToleranceMm { get; set; } = 50;

    public bool TakeScreenshots { get; set; } = true;

    /// <summary>
    /// Проверять распределение элементов ВОР по рабочим наборам.
    /// </summary>
    public bool CheckWorksets { get; set; } = true;

    /// <summary>
    /// Режим множества файлов Excel: для каждого файла Revit свои 3 файла выгрузки ВОР.
    /// </summary>
    public bool MultipleExcelFiles { get; set; } = false;

    /// <summary>
    /// Сверять коэффициент армирования с таблицей из ЗнП. Если выключено — параметр проверяется только на заполненность.
    /// </summary>
    public bool CheckReinforcementNorm { get; set; } = true;

    public ProjectCard Project { get; set; } = new();
}

using System.Collections.Generic;

using Autodesk.Revit.DB;

using RevitLintelsManager.Models;

namespace RevitLintelsManager.Services.Geometry;

/// <summary>Измеряет кладку и конструкции над верхним центром проёма.</summary>
internal interface IAboveOpeningAnalyzer {
    /// <summary>Измеряет высоту непрерывной кладки и расстояние до верхней конструкции.</summary>
    /// <param name="geometry">Общие геометрические ресурсы текущего чтения.</param>
    /// <param name="openings">Проёмы результирующих строк.</param>
    /// <param name="structures">Кладка и ограничивающие конструкции выбранной стадии и признаки неполноты.</param>
    /// <param name="phaseId">Стадия проекта для выбора соответствующей стадии связи.</param>
    /// <returns>Независимые результаты для каждого переданного проёма.</returns>
    IReadOnlyList<AboveOpeningFacts> ReadAboveOpenings(
        IGeometryReadContext geometry,
        IReadOnlyList<ManagerOpeningSnapshot> openings,
        (IReadOnlyList<StructureCandidate> Candidates, bool Incomplete, bool MasonryIncomplete) structures,
        ElementId phaseId);
}

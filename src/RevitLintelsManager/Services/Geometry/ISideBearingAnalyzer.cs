using System.Collections.Generic;

using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Services.Geometry;

/// <summary>Измеряет кладку и контакты у физических боковых границ проёма.</summary>
internal interface ISideBearingAnalyzer {
    /// <summary>Измеряет опирание и примыкания независимо для каждой стороны.</summary>
    /// <param name="geometry">Общие геометрические ресурсы текущего чтения.</param>
    /// <param name="openings">Проёмы результирующих строк.</param>
    /// <param name="structures">Кандидаты выбранной стадии и признак неполноты их каталога.</param>
    /// <param name="config">Неизменяемые настройки сессии.</param>
    /// <returns>Физические стороны проёмов и доказанные признаки крепления.</returns>
    IReadOnlyList<OpeningBearingFacts> ReadSideBearings(
        IGeometryReadContext geometry,
        IReadOnlyList<ManagerOpeningSnapshot> openings,
        (IReadOnlyList<StructureCandidate> Candidates, bool Incomplete) structures,
        ManagerConfigSnapshot config);

    /// <summary>Подтверждает выходящие за торец хоста концы существующих перемычек внутри соседних стен.</summary>
    /// <param name="geometry">Общие геометрические ресурсы текущего чтения.</param>
    /// <param name="matches">Сопоставленные строки со снимками существующих перемычек.</param>
    /// <param name="walls">Соседние стены выбранной стадии с признаками перечня ЖБ.</param>
    /// <param name="family">Идентификатор семейства и подтверждённое направление его левого конца.</param>
    /// <returns>Строки с признаками сохранения фактического конца.</returns>
    IReadOnlyList<OpeningLintelMatch> ReadRetainedEnds(
        IGeometryReadContext geometry,
        IReadOnlyList<OpeningLintelMatch> matches,
        IReadOnlyList<EndWallSnapshot> walls,
        (string Id, int? LeftSign) family);
}

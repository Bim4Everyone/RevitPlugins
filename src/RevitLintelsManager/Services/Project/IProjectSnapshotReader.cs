using System.Collections.Generic;

using Autodesk.Revit.DB;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Geometry;

namespace RevitLintelsManager.Services.Project;

/// <summary>Применяет фильтры семейств и стадии, собирает снимок для анализа менеджером.</summary>
internal interface IProjectSnapshotReader {
    /// <summary>Начинает следить за изменениями определений семейств и аннотаций в исходном документе.</summary>
    /// <param name="config">Настроенные семейства, типы и общие параметры текущей сессии.</param>
    /// <returns>Подписки сессии, освобождаемые в контексте Revit при закрытии менеджера.</returns>
    ProjectReadCache TrackDocumentChanges(ManagerConfigSnapshot config);

    /// <summary>Читает экземпляр после размещения и регенерации в текущей транзакции.</summary>
    /// <param name="instance">Созданная перемычка.</param>
    /// <param name="geometry">Контекст с заранее прочитанными определениями семейств.</param>
    /// <param name="config">Настройки сессии.</param>
    /// <returns>Текущие геометрия, параметры и идентификаторы перемычки.</returns>
    ManagerLintelSnapshot ReadInstalledLintel(
        FamilyInstance instance,
        IGeometryReadContext geometry,
        ManagerConfigSnapshot config);

    /// <summary>Проверяет наличие подходящих экземпляров по фильтрам полного чтения.</summary>
    /// <param name="collector">Коллектор элементов диапазона, подготовленный вызывающей стороной.</param>
    /// <param name="config">Неизменяемые настройки сессии.</param>
    /// <param name="phaseId">Выбранная стадия исходного документа.</param>
    /// <returns>Наличие хотя бы одного экземпляра.</returns>
    bool HasMatchingFamilies(FilteredElementCollector collector, ManagerConfigSnapshot config, ElementId phaseId);

    /// <summary>Читает числовые идентификаторы экземпляров диапазона без чтения геометрии.</summary>
    /// <param name="collector">Коллектор текущего вида или выделения.</param>
    /// <returns>Набор идентификаторов для проекции снимка.</returns>
    HashSet<long> GetScopeIds(FilteredElementCollector collector);

    /// <summary>Собирает элементы заданного диапазона и факты их геометрического анализа.</summary>
    /// <param name="config">Неизменяемые настройки сессии.</param>
    /// <param name="phaseId">Выбранная стадия исходного документа.</param>
    /// <param name="scope">Диапазон анализа.</param>
    /// <param name="collector">Коллектор элементов диапазона, подготовленный вызывающей стороной.</param>
    /// <returns>Материализованный снимок выбранного диапазона.</returns>
    ManagerProjectSnapshot ReadScopeSnapshot(
        ManagerConfigSnapshot config,
        ElementId phaseId,
        ManagerScope scope,
        FilteredElementCollector collector);
}

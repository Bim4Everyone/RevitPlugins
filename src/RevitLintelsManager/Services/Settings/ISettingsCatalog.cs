using System.Collections.Generic;

using Autodesk.Revit.DB;

using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Services.Settings;

/// <summary>Справочные данные исходного проекта для двух команд настроек и менеджера.</summary>
internal interface ISettingsCatalog {

    string ProjectTitle { get; }
    IEnumerable<RevitFamily> LintelFamilies { get; }
    IEnumerable<RevitFamily> OpeningFamilies { get; }
    IEnumerable<WallType> WallTypes { get; }
    IEnumerable<string> PhaseNames { get; }

    /// <summary>Отбирает семейства проёмов по сохранённым именам и проверяет наличие ширины.</summary>
    /// <param name="names">Имена семейств или null для полного каталога настроек.</param>
    /// <returns>Подходящие семейства из текущего документа.</returns>
    IEnumerable<RevitFamily> GetOpeningFamilies(ISet<string> names);

    /// <summary>Находит стадию по имени или выбирает последнюю по порядку стадий проекта.</summary>
    /// <param name="name">Сохранённое имя стадии.</param>
    /// <returns>Идентификатор стадии или null, если в документе нет стадий.</returns>
    ElementId ResolvePhaseId(string name);

    /// <summary>Читает текущие идентификатор и имя назначенной стадии.</summary>
    /// <param name="id">Проверенный идентификатор стадии в исходном документе.</param>
    /// <returns>Неизменяемый ключ стадии.</returns>
    ConfigElementKey GetPhaseKey(ElementId id);

    /// <summary>Собирает типы допустимых категорий конструкций.</summary>
    /// <returns>Каталог типов текущего проекта без живых элементов.</returns>
    IReadOnlyList<StructureTypeSelection> GetStructureTypes();

    /// <summary>Освобождает каталоги запуска перед немодальной работой.</summary>
    void ReleaseCatalogs();
}

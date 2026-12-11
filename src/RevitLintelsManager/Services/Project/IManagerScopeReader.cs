using System.Collections.Generic;

using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Services.Project;

/// <summary>Диапазон немодальной сессии и результат его чтения в исходном документе.</summary>
internal interface IManagerScopeReader {
    /// <summary>Фиксирует признаки вида или выделения, влияющие на диапазон.</summary>
    /// <param name="scope">Текущий диапазон менеджера.</param>
    /// <returns>Данные для сравнения при следующем Idling.</returns>
    ManagerScopeStamp CaptureScopeStamp(ManagerScope scope);

    /// <summary>Сверяет состав диапазона после изменения границ текущего вида.</summary>
    /// <param name="context">Последний опубликованный контекст.</param>
    /// <param name="config">Настройки для проверки первого экземпляра на ранее пустом виде.</param>
    /// <returns>Изменился ли набор видимых экземпляров.</returns>
    bool HasViewMembershipChanged(ManagerDocumentContext context, ManagerConfigSnapshot config);

    /// <summary>Читает факты исходного документа в Execute обработчика ExternalEvent.</summary>
    /// <param name="app">Приложение текущего вызова.</param>
    /// <param name="request">Диапазон, токен и поколение запроса.</param>
    /// <param name="state">Исходные настройки и контекст сессии.</param>
    /// <param name="initialContext">Вид и выделение до подготовки служебного вида при запуске.</param>
    /// <returns>Снимок или null при недоступном исходном документе.</returns>
    /// <exception cref="System.InvalidOperationException">Выбранная стадия удалена из документа.</exception>
    ManagerDocumentContext ReadDocumentContext(
        UIApplication app,
        ManagerRequest request,
        ManagerSessionState state,
        (View View, ICollection<ElementId> Selection)? initialContext);
}

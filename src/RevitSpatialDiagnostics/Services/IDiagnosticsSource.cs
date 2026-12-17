using System.Collections.Generic;

using Autodesk.Revit.DB;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services;

/// <summary>Готовит данные для окна в контексте Revit.</summary>
internal interface IDiagnosticsSource {
    /// <summary>Считывает и проверяет объекты исходного документа.</summary>
    /// <returns>Данные обеих вкладок с результатами подключённых проверок.</returns>
    DiagnosticsSnapshot Read();

    /// <summary>Есть ещё помещения, ожидающие проверки после изменения модели.</summary>
    bool HasPending { get; }

    /// <summary>Проверяет активное помещение первым и возвращает снимок только при изменении результатов.</summary>
    DiagnosticsSnapshot? Refresh(string? activeId, IReadOnlyCollection<ElementId> changes, bool verify);
}

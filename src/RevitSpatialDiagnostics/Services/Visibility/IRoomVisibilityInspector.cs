using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services.Visibility;

/// <summary>Проверяет видимость без смены активного плана, выделения и настроек вида.</summary>
internal interface IRoomVisibilityInspector {
    /// <summary>Проверяет настройки и ранее полученные данные без построения графики плана.</summary>
    /// <param name="room">Помещение исходного документа.</param>
    /// <param name="plan">План этажа того же документа.</param>
    /// <param name="insideCrop">Попадание точки, отсутствие пересечения или неопределённое пересечение.</param>
    /// <returns>Достоверный результат или null, если требуется выборка элементов вида.</returns>
    RoomVisibility? TryInspectFast(Room room, ViewPlan plan, bool? insideCrop);

    /// <summary>Проверяет настройки вида и возможность выбора одного помещения в контексте Revit.</summary>
    /// <param name="room">Помещение исходного документа.</param>
    /// <param name="plan">План этажа того же документа.</param>
    /// <param name="insideCrop">Точка внутри, помещение целиком снаружи или неопределённое пересечение.</param>
    /// <returns>Статус и все обнаруженные причины скрытия или неопределённости.</returns>
    RoomVisibility Inspect(Room room, ViewPlan plan, bool? insideCrop);

    /// <summary>Удаляет устаревшие сведения о составе помещений на планах.</summary>
    /// <param name="planId">Идентификатор изменённого плана или null для сброса всех планов.</param>
    void Invalidate(ElementId? planId);
}

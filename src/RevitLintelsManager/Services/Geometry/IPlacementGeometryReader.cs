using System.Collections.Generic;

using Autodesk.Revit.DB;

using RevitLintelsManager.Models;

namespace RevitLintelsManager.Services.Geometry;

/// <summary>Геометрические факты для сопоставления проёма и перемычки в текущем чтении.</summary>
internal interface IPlacementGeometryReader {
    /// <summary>Определяет плоскости привязки и ориентацию перемычки.</summary>
    /// <param name="geometry">Общие геометрические ресурсы текущего чтения.</param>
    /// <param name="instance">Экземпляр исходного документа.</param>
    /// <returns>Факты привязки с причиной возможной недоступности.</returns>
    GeometryFacts ReadLintelGeometry(IGeometryReadContext geometry, FamilyInstance instance);

    /// <summary>Собирает общий контур по граням экземпляра в соосных стенах кладки.</summary>
    /// <param name="geometry">Общие геометрические ресурсы текущего чтения.</param>
    /// <param name="instance">Экземпляр проёма исходного документа.</param>
    /// <param name="widthMm">Ширина из системного параметра в миллиметрах.</param>
    /// <param name="headHeightMm">Встроенная отметка верха относительно уровня для проверки неполного контура в миллиметрах.</param>
    /// <param name="candidates">Соседние стены, допущенные по стадии и типу.</param>
    /// <returns>Основная стена для подбора и геометрия всего проёма.</returns>
    (Wall Wall, GeometryFacts Geometry) ReadAdjacentOpeningGeometry(IGeometryReadContext geometry,
        FamilyInstance instance, double? widthMm, double? headHeightMm, IEnumerable<Wall> candidates);
}

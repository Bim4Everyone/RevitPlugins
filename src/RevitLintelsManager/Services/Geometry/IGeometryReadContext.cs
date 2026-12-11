using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitLintelsManager.Models;
using RevitLintelsManager.Services.Project;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Services.Geometry;

/// <summary>Геометрические ресурсы одного чтения в API-контексте исходного документа.</summary>
internal interface IGeometryReadContext : IDisposable {
    Document Document { get; }
    ProcessingReadData ProcessingData { get; set; }
    ProjectReadCache SessionCache { get; set; }

    /// <summary>Получает мировые границы элемента в текущем поколении.</summary>
    /// <param name="owner">Владелец геометрии.</param>
    /// <returns>Границы для предварительного отбора или null.</returns>
    GeometryBounds GetBounds(Element owner);

    /// <summary>Вычисляет общие границы элемента и владельцев его вложенной геометрии.</summary>
    /// <param name="element">Проверяемая конструкция.</param>
    /// <returns>Охватывающие границы или null при неполных данных.</returns>
    GeometryBounds GetOwnerEnvelope(Element element);

    /// <summary>Перечисляет сам элемент и дерево его собственных вложенных экземпляров.</summary>
    /// <param name="root">Корневой элемент в текущем документе.</param>
    /// <returns>Владельцы геометрии, включая null при недоступном вложенном элементе.</returns>
    IEnumerable<Element> GetGeometryOwners(Element root);

    /// <summary>Пересекает конечный отрезок с внутренностью тел элемента.</summary>
    /// <param name="candidate">Элемент исходного документа.</param>
    /// <param name="start">Начало отрезка.</param>
    /// <param name="end">Конец отрезка.</param>
    /// <returns>Интервалы в футах, пустой список при промахе или null при недоступной геометрии.</returns>
    IReadOnlyList<MaterialInterval> Intersect(Element candidate, XYZ start, XYZ end);

    /// <summary>Возвращает точку нижней грани, закрывающей всю верхнюю границу выреза.</summary>
    XYZ ReadOpeningHead(Element candidate, XYZ center, IReadOnlyList<XYZ> corners, XYZ up);

    /// <summary>Измеряет расстояния до тел конструкции по всей толщине перемычки на отметке опирания.</summary>
    /// <param name="candidate">Настроенная ЖБ или металлическая конструкция.</param>
    /// <param name="start">Середина торца проёма на отметке опирания.</param>
    /// <param name="direction">Единичный вектор от кромки проёма наружу.</param>
    /// <param name="zoneSize">Толщина перемычки и длина зоны опирания по правилу в футах.</param>
    /// <returns>Дистанции в футах, пустой список при промахе или null при недоступной геометрии.</returns>
    IReadOnlyList<double> ReadBearingDistances(
        Element candidate,
        XYZ start,
        XYZ direction,
        (double Thickness, double Reach) zoneSize);

    /// <summary>Определяет физическую систему координат прямой вертикальной стены.</summary>
    /// <param name="wall">Стена-хост проёма.</param>
    /// <returns>Локальная система или null для неподдерживаемой стены.</returns>
    WallFrame GetWallFrame(Wall wall);

    /// <summary>Подтверждает, что все тела стены лежат на заданной отметке или выше.</summary>
    /// <param name="wall">Стена, в которой проверяется вырез.</param>
    /// <param name="elevation">Отметка в координатах модели во футах.</param>
    /// <returns>Признак подтверждённого отсутствия материала ниже отметки.</returns>
    bool HasNoMaterialBelow(Wall wall, double elevation);

    /// <summary>Читает плоскости, определяющие начало загруженного семейства.</summary>
    /// <param name="family">Определение семейства.</param>
    /// <returns>Имена трёх плоскостей или null при неопределённой привязке.</returns>
    (string X, string Y, string Z)? GetOriginPlanes(Family family);

    /// <summary>Подготавливает центральные плоскости размещённых проёмов до чтения геометрии модели.</summary>
    /// <param name="openings">Экземпляры проёмов, прошедшие фильтры расчёта.</param>
    void ReadOpeningPlanes(IEnumerable<FamilyInstance> openings);

    /// <summary>Получает центральную плоскость проёма или перемычки из снимка расчёта.</summary>
    /// <param name="instance">Экземпляр исходного документа.</param>
    /// <returns>Имя и подписанная локальная координата по ширине, если плоскость подтверждена.</returns>
    (string Name, double Offset)? GetWidthPlane(FamilyInstance instance);

    /// <summary>Читает координату плоскости начала по локальной оси ширины семейства.</summary>
    /// <param name="family">Определение семейства.</param>
    /// <returns>Координата в футах или null при неподтверждённой плоскости.</returns>
    double? GetWidthOriginOffset(Family family);

    /// <summary>Индексирует грани вырезов хоста по породившим их вставкам.</summary>
    /// <param name="wall">Стена-хост проёма.</param>
    /// <returns>Грани по идентификатору вставки или null при недоступном теле стены.</returns>
    ILookup<ElementId, Face> GetRevealFaces(Wall wall);
}

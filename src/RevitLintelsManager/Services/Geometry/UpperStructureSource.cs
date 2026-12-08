using System.Collections.Generic;

using Autodesk.Revit.DB;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Services.Geometry;

internal sealed class UpperStructureSource(Element element, string uniqueId, BuiltInCategory category,
    IGeometryReadContext geometry, Transform fromProject = null,
    UpperStructureMaterial material = UpperStructureMaterial.Unknown) {
    public string UniqueId { get; } = uniqueId;
    public BuiltInCategory Category { get; } = category;
    public IGeometryReadContext Geometry { get; } = geometry;
    public Transform FromProject { get; } = fromProject;

    /// <summary>Измеряет интервалы вдоль отрезка в координатах проекта, включая размещение связи.</summary>
    public IReadOnlyList<MaterialInterval> Intersect(XYZ start, XYZ end) =>
        Geometry.Intersect(element ?? Geometry.Document.GetElement(UniqueId),
            FromProject?.OfPoint(start) ?? start, FromProject?.OfPoint(end) ?? end);

    /// <summary>Сохраняет категорию, материал и принадлежность пересечения исходному документу или связи.</summary>
    public UpperStructureHit CreateHit(double distanceFeet) {
        return new UpperStructureHit(Category.ToString(), distanceFeet, Category == BuiltInCategory.OST_Floors,
            FromProject is not null, material);
    }
}

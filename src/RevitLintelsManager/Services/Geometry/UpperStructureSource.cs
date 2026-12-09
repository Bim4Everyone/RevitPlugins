using System.Collections.Generic;

using Autodesk.Revit.DB;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Services.Geometry;

internal sealed class UpperStructureSource(
    Element element,
    string uniqueId,
    BuiltInCategory category,
    IGeometryReadContext geometry,
    Transform fromProject = null,
    UpperStructureMaterial material = UpperStructureMaterial.Unknown) {
    private readonly Transform _fromProject = fromProject;
    private readonly IGeometryReadContext _geometry = geometry;

    public string UniqueId { get; } = uniqueId;
    public BuiltInCategory Category { get; } = category;

    /// <summary>Измеряет интервалы вдоль отрезка в координатах проекта, включая размещение связи.</summary>
    public IReadOnlyList<MaterialInterval> Intersect(XYZ start, XYZ end) {
        return _geometry.Intersect(
            element ?? _geometry.Document.GetElement(UniqueId),
            _fromProject?.OfPoint(start) ?? start,
            _fromProject?.OfPoint(end) ?? end);
    }

    /// <summary>Сохраняет категорию, материал и принадлежность пересечения исходному документу или связи.</summary>
    public UpperStructureHit CreateHit(double distanceFeet) {
        return new UpperStructureHit(
            Category.ToString(),
            distanceFeet,
            Category == BuiltInCategory.OST_Floors,
            _fromProject is not null,
            material);
    }
}

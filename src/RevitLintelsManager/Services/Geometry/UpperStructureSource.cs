using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Struct;

using static RevitLintelsManager.Services.Geometry.RevitGeometry;

namespace RevitLintelsManager.Services.Geometry;

internal sealed class UpperStructureSource(
    Element element,
    string uniqueId,
    BuiltInCategory category,
    IGeometryReadContext geometry,
    Transform fromProject = null,
    UpperStructureMaterial material = UpperStructureMaterial.Unknown,
    bool masonry = false) {
    private readonly Transform _fromProject = fromProject;
    private readonly IGeometryReadContext _geometry = geometry;

    public string UniqueId { get; } = uniqueId;
    public BuiltInCategory Category { get; } = category;
    public bool Masonry { get; } = masonry;

    /// <summary>Измеряет интервалы вдоль отрезка в координатах проекта, включая размещение связи.</summary>
    public IReadOnlyList<MaterialInterval> Intersect(XYZ start, XYZ end) {
        return _geometry.Intersect(
            element ?? _geometry.Document.GetElement(UniqueId),
            _fromProject?.OfPoint(start) ?? start,
            _fromProject?.OfPoint(end) ?? end);
    }

    /// <summary>Подтверждает верхнюю грань по контуру проёма в системе владельца конструкции.</summary>
    public GeometryPoint? ReadHead(GeometryPoint center, IReadOnlyList<XYZ> corners) {
        var point = AsXyz(center);
        var head = _geometry.ReadOpeningHead(
            element ?? _geometry.Document.GetElement(UniqueId),
            _fromProject?.OfPoint(point) ?? point,
            _fromProject is null ? corners : corners.Select(_fromProject.OfPoint).ToArray(),
            _fromProject?.OfVector(XYZ.BasisZ).Normalize() ?? XYZ.BasisZ);
        if(head is null) {
            return null;
        }

        if(_fromProject is null) {
            return AsPoint(head);
        }

        using var toProject = _fromProject.Inverse;
        return AsPoint(toProject.OfPoint(head));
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

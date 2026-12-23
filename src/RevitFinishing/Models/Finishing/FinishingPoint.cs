using System;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Revit;
using dosymep.Revit.Geometry;

namespace RevitFinishing.Models.Finishing;

/// <summary>Расчётная точка отделки и способ проверки её положения в режиме АР.</summary>
internal class FinishingPoint(XYZ position, bool checkInPlan) {
    public XYZ Position { get; } = position;
    public bool CheckInPlan { get; } = checkInPlan;

    /// <summary>Определяет точку экземпляра в координатах документа, если доступна его геометрия.</summary>
    public static FinishingPoint Create(Element element) {
        var box = element.GetBoundingBox();
        if(element is Wall { Location: LocationCurve { Curve: Arc arc } }) {
            var middle = arc.Evaluate(0.5, true);
            double height = box == null ? middle.Z : (box.Min.Z + box.Max.Z) / 2;
            return new FinishingPoint(new XYZ(middle.X, middle.Y, height), true);
        }

        var point = GetGeometryPoint(element) ?? GetBoxCenter(box);
        return point == null ? null : new FinishingPoint(point, element is Floor);
    }

    // Для стен берёт центр габаритов крупнейшего тела, для полов и потолков — точку на грани.
    private static XYZ GetGeometryPoint(Element element) {
        try {
            using var options = new Options { DetailLevel = ViewDetailLevel.Fine };
            var solids = element
                .GetSolids(options)
                .Where(solid => solid.Faces.Size > 0);
            if(element is Floor or Ceiling) {
                var face = solids
                    .Select(solid => GetHorizontalFace(solid, element is Floor))
                    .Where(candidate => candidate != null)
                    .OrderByDescending(candidate => candidate.Area)
                    .FirstOrDefault();
                return face == null ? null : GetFaceCenter(face);
            }

            var largest = solids
                .OrderByDescending(solid => solid.Volume)
                .FirstOrDefault();
            return GetBoxCenter(largest?.GetBoundingBox());
        } catch(Autodesk.Revit.Exceptions.InvalidOperationException) {
            // При недоступной геометрии остаётся центр габаритов экземпляра.
            return null;
        }
    }

    // Учитывает локальную систему координат габаритов тела.
    private static XYZ GetBoxCenter(BoundingBoxXYZ box) {
        return box?.Transform.OfPoint((box.Min + box.Max) / 2);
    }

    // Выбирает верхнюю грань пола или нижнюю грань потолка, при уклоне — крупнейшую плоскую.
    private static PlanarFace GetHorizontalFace(Solid solid, bool preferTop) {
        const double minVerticalComponent = 0.99;
        var faces = solid.Faces
            .OfType<PlanarFace>()
            .ToList();
        var horizontal = faces
            .Where(face => Math.Abs(face.FaceNormal.Z) >= minVerticalComponent)
            .OrderByDescending(face => preferTop ? face.Origin.Z : -face.Origin.Z)
            .ThenByDescending(face => face.Area)
            .FirstOrDefault();

        return horizontal ?? faces
            .OrderByDescending(face => face.Area)
            .FirstOrDefault();
    }

    // Для вогнутой грани или отверстия заменяет внешний центр центром крупнейшего треугольника.
    private static XYZ GetFaceCenter(PlanarFace face) {
        using var mesh = face.Triangulate();
        if(mesh == null) {
            return null;
        }

        double totalArea = 0;
        double largestArea = 0;
        var weightedSum = XYZ.Zero;
        XYZ largestCenter = null;
        for(int i = 0; i < mesh.NumTriangles; i++) {
            var triangle = mesh.get_Triangle(i);
            var a = triangle.get_Vertex(0);
            var b = triangle.get_Vertex(1);
            var c = triangle.get_Vertex(2);
            var normal = (b - a).CrossProduct(c - a);
            double area = normal.GetLength() / 2;
            var center = (a + b + c) / 3;
            weightedSum += center * area;
            totalArea += area;
            if(area > largestArea) {
                largestArea = area;
                largestCenter = center;
            }
        }

        if(totalArea == 0) {
            return null;
        }

        var centroid = weightedSum / totalArea;
        return face.Project(centroid) == null ? largestCenter : centroid;
    }
}

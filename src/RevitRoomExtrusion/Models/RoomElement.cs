using System;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;


namespace RevitRoomExtrusion.Models;
internal class RoomElement {
    private readonly RevitRepository _revitRepository;
    private readonly Room _room;
    private readonly View3D _view3D;
    private readonly double _normalDirection = -100000;

    private static readonly ElementMulticategoryFilter _multiCategoryFilter = new(
        [
            BuiltInCategory.OST_StructuralFoundation,
            BuiltInCategory.OST_Floors
        ]);

    public RoomElement(RevitRepository revitRepository, Room room, View3D view3D) {
        _revitRepository = revitRepository;
        _room = room;
        _view3D = view3D;
    }

    public Room Room => _room;

    // Метод получения точки размещения помещения
    public double GetOriginalLocationPoint() {
        var locationPoint = _room.Location as LocationPoint;
        return locationPoint.Point.Z;
    }

    /// <summary>Определяет отметку пола для размещённого помещения.</summary>
    public int? GetCleanFloorLocationPoint() {
        if(_room.Location is not LocationPoint location) {
            return null;
        }
        var boundingBox = _room.get_BoundingBox(null);
        if(boundingBox == null) {
            return Convert.ToInt32(UnitUtils.ConvertFromInternalUnits(location.Point.Z, UnitTypeId.Millimeters));
        }
        var pointCenter = (boundingBox.Max + boundingBox.Min) / 2;
        var pointDirection = new XYZ(pointCenter.X, pointCenter.Y, _normalDirection);

        var referenceWithContext = GetReferenceWithContext(pointCenter, pointDirection);
        double foundElementLocation;
        if(referenceWithContext != null) {
            double proximity = referenceWithContext.Proximity;
            foundElementLocation = pointCenter.Z - proximity - _revitRepository.GetBasePointLocation();
        } else {
            foundElementLocation = boundingBox.Min.Z;
        }
        double convertedFoundElementLocation = UnitUtils.ConvertFromInternalUnits(
            foundElementLocation, UnitTypeId.Millimeters);
        return Convert.ToInt32(Math.Round(convertedFoundElementLocation));
    }

    // Метод получения объекта ReferenceWithContext
    private ReferenceWithContext GetReferenceWithContext(XYZ pointCenter, XYZ pointDirection) {
        var refIntersec = new ReferenceIntersector(
            _multiCategoryFilter, FindReferenceTarget.Element, _view3D);
        return refIntersec.FindNearest(pointCenter, pointDirection);
    }

    /// <summary>Собирает профиль выдавливания из всех петель границы помещения.</summary>
    public CurveArrArray GetBoundaryArrArray() {
        using var options = new SpatialElementBoundaryOptions();
        var listListSegments = _room.GetBoundarySegments(options);
        var curveArrArray = new CurveArrArray();
        if(listListSegments == null) {
            return curveArrArray;
        }
        foreach(var listSegments in listListSegments) {
            var curveArray = new CurveArray();
            foreach(var boundarySegment in listSegments) {
                var curve = boundarySegment.GetCurve();
                curveArray.Append(curve);
            }
            curveArrArray.Append(curveArray);
        }
        return curveArrArray;
    }
}

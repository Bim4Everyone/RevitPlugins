using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;

using dosymep.Revit;
using dosymep.Revit.Geometry;
using dosymep.SimpleServices;


namespace RevitRoomExtrusion.Models;
internal class RevitRepository {
    private readonly ILocalizationService _localizationService;

    public RevitRepository(UIApplication uiApplication, ILocalizationService localizationService) {
        UIApplication = uiApplication;
        _localizationService = localizationService;
    }

    public UIApplication UIApplication { get; }
    public UIDocument ActiveUIDocument => UIApplication.ActiveUIDocument;
    public Application Application => UIApplication.Application;
    public Document Document => ActiveUIDocument.Document;

    // Метод получения 3Д-вида
    public View3D GetView3D(string familyName) {
        string name3Dview = string.Format(
            _localizationService.GetLocalizedString("RevitRepository.ViewName"), Application.Username, familyName);
        var view = new FilteredElementCollector(Document)
            .OfClass(typeof(View3D))
            .Where(v => v.Name.Equals(name3Dview, StringComparison.OrdinalIgnoreCase))
            .Cast<View3D>()
            .FirstOrDefault();
        return view ?? CreateView3D(name3Dview);
    }

    // Метод получения выделенных помещений в Ревит 
    public List<Room> GetSelectedRooms() {
        return ActiveUIDocument.GetSelectedElements()
            .OfType<Room>()
            .ToList();
    }

    /// <summary>Возвращает имена всех семейств проекта, включая семейства без экземпляров.</summary>
    public HashSet<string> GetFamilyNames() {
        var names = new FilteredElementCollector(Document).OfClass(typeof(Family)).Select(family => family.Name);
        return new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
    }

    // Метод получения типа семейства
    public FamilySymbol GetFamilySymbol(Family family) {
        ElementFilter filter = new FamilySymbolFilter(family.Id);
        return new FilteredElementCollector(Document)
            .WherePasses(filter)
            .Cast<FamilySymbol>()
            .First();
    }

    // Метод получения базовой точки проекта
    public double GetBasePointLocation() {
        var basePoint = BasePoint.GetProjectBasePoint(Document);
        return basePoint.Position.Z;
    }

    /// <summary>Возвращает профили всех объединённых объёмов, включая раздельные участки и отверстия.</summary>
    public IList<CurveArrArray> GetUnitedProfiles(IReadOnlyCollection<Extrusion> extrusions) {
        var solids = new List<Solid>();
        foreach(var extrusion in extrusions) {
            var parts = extrusion.GetSolids().Where(solid => solid.Volume > 0).ToList();
            if(parts.Count == 0) {
                return [];
            }
            solids.AddRange(parts);
        }

        var profiles = new List<CurveArrArray>();
        foreach(var solid in SolidExtensions.CreateUnitedSolids(solids)) {
            var bottomFaces = solid.Faces.OfType<PlanarFace>()
                .Where(face => face.FaceNormal.IsAlmostEqualTo(-XYZ.BasisZ)).ToList();
            if(bottomFaces.Count == 0) {
                return [];
            }
            profiles.AddRange(bottomFaces.Select(GetFaceProfile));
        }
        return profiles;
    }

    // Собирает ориентированные петли грани вместе с границами отверстий.
    private static CurveArrArray GetFaceProfile(PlanarFace face) {
        var profile = new CurveArrArray();
        foreach(var loop in face.GetEdgesAsCurveLoops()) {
            var curves = new CurveArray();
            foreach(var curve in loop) {
                curves.Append(curve);
            }
            profile.Append(curves);
        }
        return profile;
    }

    // Метод получения списка всех пересекающихся пар
    public IEnumerable<Curve> GetEqualCurves(List<Curve> curves) {
        var curvesIntersect = new List<Curve>();
        foreach(var (first, second) in GetPairs(curves)) {
            if(IntersectOptions.IsEqual(first, second)) {
                curvesIntersect.Add(first);
                curvesIntersect.Add(second);
            }
        }
        return curvesIntersect;
    }

    // Метод создания 3Д-вида
    private View3D CreateView3D(string name3Dview) {
        var viewTypes = new FilteredElementCollector(Document)
            .OfClass(typeof(ViewFamilyType))
            .Cast<ViewFamilyType>();
        var viewTypes3D = viewTypes
            .Where(vt => vt.ViewFamily == ViewFamily.ThreeDimensional)
            .First();
        var view3D = View3D.CreateIsometric(Document, viewTypes3D.Id);
        view3D.Name = name3Dview;
        return view3D;
    }

    // Метод получения пересекающихся пар
    private IEnumerable<(Curve First, Curve Second)> GetPairs(List<Curve> curves) {
        for(int i = 0; i < curves.Count; i++) {
            for(int j = i + 1; j < curves.Count; j++) {
                yield return (curves[i], curves[j]);
            }
        }
    }
}

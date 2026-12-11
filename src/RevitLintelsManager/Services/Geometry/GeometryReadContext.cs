using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Revit;
using dosymep.SimpleServices;

using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Project;
using RevitLintelsManager.Struct;

using static RevitLintelsManager.Services.Revit.RevitElementRead;
using static RevitLintelsManager.Services.Geometry.RevitGeometry;

namespace RevitLintelsManager.Services.Geometry;

/// <summary>Владеет геометрией и кэшами исходного документа до конца одного чтения.</summary>
internal sealed class GeometryReadContext(Document document, ILocalizationService localization) : IGeometryReadContext {
    private readonly Dictionary<ElementId, GeometryBounds> _bounds = [];
    private readonly List<GeometryElement> _geometry = [];

    private readonly Options _options = new() {
        DetailLevel = ViewDetailLevel.Fine,
        ComputeReferences = false
    };

    private readonly Dictionary<ElementId, ILookup<ElementId, Face>> _reveals = [];

    private readonly Dictionary<ElementId, List<Solid>> _solids = [];
    private readonly Dictionary<ElementId, WallFrame> _wallFrames = [];

    public Document Document => document;
    public ProcessingReadData ProcessingData { get; set; } = new();
    public ProjectReadCache SessionCache { get; set; }

    /// <inheritdoc />
    public void Dispose() {
        _solids.Clear();
        _wallFrames.Clear();
        _bounds.Clear();
        _reveals.Clear();
        for(int index = _geometry.Count - 1; index >= 0; index--) {
            _geometry[index].Dispose();
        }

        _geometry.Clear();
        _options.Dispose();
    }

    /// <summary>Интервалы материала, пустой список при промахе, null при непригодных данных.</summary>
    public IReadOnlyList<MaterialInterval> Intersect(Element candidate, XYZ start, XYZ end) {
        if(candidate is null
           || !candidate.IsValidObject
           || !candidate.Document.Equals(document)
           || !IsFinitePoint(start)
           || !IsFinitePoint(end)
           || !XYZ.IsWithinLengthLimits(start)
           || !XYZ.IsWithinLengthLimits(end)
           || start.DistanceTo(end) <= document.Application.ShortCurveTolerance) {
            return null;
        }

        return ReadOptional(() => IntersectCandidate(candidate, start, end));
    }

    /// <inheritdoc />
    public XYZ ReadOpeningHead(Element candidate, XYZ center, IReadOnlyList<XYZ> corners, XYZ up) {
        if(candidate is null) {
            return null;
        }

        return ReadOptional(() => {
            var owners = GetGeometryOwners(candidate).ToList();
            var solids = owners.Contains(null) ? null : GetSolids(candidate, owners);
            if(solids is null) {
                return null;
            }

            var faces = solids
                .SelectMany(solid => solid.Faces.OfType<PlanarFace>())
                .Where(face => face.FaceNormal.DotProduct(up) < 0
                               && face.FaceNormal.CrossProduct(up).GetLength() <= PluginConfig.SystemPluginConfig.DirectionEpsilon
                               && Math.Abs((face.Origin - center).DotProduct(up)) <= _lengthEpsilon)
                .ToList();
            if(faces.Count == 0) {
                return null;
            }

            // Сравниваем контуры граней на одной отметке с учётом отверстий и стыков.
            double height = 2 * document.Application.ShortCurveTolerance;
            var offset = up * height;
            using var loop = new CurveLoop();
            for(int i = 0; i < corners.Count; i++) {
                using var edge = Line.CreateBound(corners[i] + offset, corners[(i + 1) % corners.Count] + offset);
                loop.Append(edge);
            }

            using var uncovered = GeometryCreationUtilities.CreateExtrusionGeometry([loop], up, height);
            foreach(var face in faces) {
                using var cover = GeometryCreationUtilities.CreateExtrusionGeometry(
                    face.GetEdgesAsCurveLoops(), up, 3 * height);
                BooleanOperationsUtils.ExecuteBooleanOperationModifyingOriginalSolid(
                    uncovered, cover, BooleanOperationsType.Difference);
                if(uncovered.Faces.Size == 0 || uncovered.Volume <= 0) {
                    return center + up * (face.Origin - center).DotProduct(up);
                }
            }

            return null;
        });
    }

    /// <inheritdoc />
    public IReadOnlyList<double> ReadBearingDistances(
        Element candidate,
        XYZ start,
        XYZ direction,
        (double Thickness, double Reach) zoneSize) {
        return ReadOptional<IReadOnlyList<double>>(() => {
            var owners = GetGeometryOwners(candidate)
                .ToList();
            var solids = owners.Contains(null)
                ? null
                : GetSolids(candidate, owners);
            if(solids is null) {
                return null;
            }

            // Выходим за дальнюю границу, чтобы получить сечение и для конструкции ровно на конце зоны.
            double height = 2 * document.Application.ShortCurveTolerance;
            var across = XYZ.BasisZ.CrossProduct(direction);
            var half = across * (zoneSize.Thickness / 2);
            var far = start + direction * (zoneSize.Reach + height);
            XYZ[] corners = [start - half, far - half, far + half, start + half];
            using var loop = new CurveLoop();
            for(int i = 0; i < corners.Length; i++) {
                using var edge = Line.CreateBound(corners[i], corners[(i + 1) % corners.Length]);
                loop.Append(edge);
            }

            using var zone = GeometryCreationUtilities.CreateExtrusionGeometry([loop], XYZ.BasisZ, height);
            using var baseline = Line.CreateUnbound(start - direction * height, across);
            var distances = new List<double>();
            foreach(var solid in solids) {
                using var clipped = BooleanOperationsUtils.ExecuteBooleanOperation(
                    solid,
                    zone,
                    BooleanOperationsType.Intersect);
                if(clipped.Volume <= 0) {
                    continue;
                }

                // Убираем подошвы самих конструкций: касание снизу на этой отметке не даёт бокового крепления.
                foreach(var bottom in solid.Faces
                            .OfType<PlanarFace>()
                            .Where(face => IsBearingSection(face, start.Z))) {
                    using var mask = GeometryCreationUtilities.CreateExtrusionGeometry(
                        bottom.GetEdgesAsCurveLoops(),
                        XYZ.BasisZ,
                        height * 2);
                    BooleanOperationsUtils.ExecuteBooleanOperationModifyingOriginalSolid(
                        clipped,
                        mask,
                        BooleanOperationsType.Difference);
                    if(clipped.Faces.Size == 0) {
                        break;
                    }
                }

                foreach(var face in clipped.Faces
                            .OfType<PlanarFace>()) {
                    if(IsBearingSection(face, start.Z)
                       && face.Area > 0) {
                        distances.Add(GetSectionDistance(face, start, direction, baseline));
                    }
                }
            }

            return distances;
        });
    }

    /// <inheritdoc />
    public IEnumerable<Element> GetGeometryOwners(Element root) {
        var visited = new HashSet<ElementId>();
        var remaining = new Stack<Element>();
        remaining.Push(root);
        while(remaining.Count > 0) {
            var owner = remaining.Pop();
            if(owner is null) {
                yield return null;
                yield break;
            }

            if(!visited.Add(owner.Id)) {
                continue;
            }

            yield return owner;
            if(owner is FamilyInstance family) {
                foreach(var id in family.GetSubComponentIds()) {
                    remaining.Push(document.GetElement(id));
                }
            }
        }
    }

    // Читает рамку каждого владельца один раз за поколение; отсутствие рамки допускает точную проверку тела.
    public GeometryBounds GetBounds(Element owner) {
        if(owner is null) {
            return null;
        }

        if(!_bounds.TryGetValue(owner.Id, out var value)) {
            using var bounds = ReadOptional(() => owner.get_BoundingBox(null));
            value = ReadOptional(() => GetWorldBounds(bounds));
            _bounds.Add(owner.Id, value);
        }

        return value;
    }

    /// <inheritdoc />
    public bool HasNoMaterialBelow(Wall wall, double elevation) {
        return GetSolids(wall, [wall])
                   ?
                   .All(solid => {
                       using var bounds = solid.GetBoundingBox();
                       return GetWorldBounds(bounds) is { } world && world.Min.Z >= elevation - _lengthEpsilon;
                   })
               == true;
    }

    // В охватывающую рамку входят также разделяемые вложенные экземпляры, участвующие в Intersect.
    public GeometryBounds GetOwnerEnvelope(Element element) {
        if(element is not FamilyInstance) {
            return GetBounds(element);
        }

        var bounds = GetGeometryOwners(element)
            .Select(GetBounds)
            .ToList();
        if(bounds
           .Any(b => b is null)) {
            return null;
        }

        if(bounds.Count == 1) {
            return bounds[0];
        }

        return new GeometryBounds(
            new GeometryPoint(
                bounds
                    .Min(b => b.Min.X),
                bounds
                    .Min(b => b.Min.Y),
                bounds
                    .Min(b => b.Min.Z)),
            new GeometryPoint(
                bounds
                    .Max(b => b.Max.X),
                bounds
                    .Max(b => b.Max.Y),
                bounds
                    .Max(b => b.Max.Z)));
    }

    /// <inheritdoc />
    public (string X, string Y, string Z)? GetOriginPlanes(Family family) {
        var lintel = ProcessingData.LintelFamily;
        return lintel?.FamilyId == family.UniqueId
            ? lintel.Origin.Full
            : null;
    }

    /// <inheritdoc />
    public (string Name, double Offset)? GetWidthPlane(FamilyInstance instance) {
        if(ProcessingData.OpeningPlanes.TryGetValue(instance.UniqueId, out var width)) {
            return width;
        }

        var lintel = ProcessingData.LintelFamily;
        return lintel?.FamilyId == instance.Symbol.Family.UniqueId
            ? lintel.Origin.Width
            : null;
    }

    /// <inheritdoc />
    public double? GetWidthOriginOffset(Family family) {
        var lintel = ProcessingData.LintelFamily;
        return lintel?.FamilyId == family.UniqueId
            ? lintel.Origin.Width?.Offset
            : null;
    }

    /// <inheritdoc />
    public void ReadOpeningPlanes(IEnumerable<FamilyInstance> openings) {
        var missing = new List<FamilyInstance>();
        foreach(var instance in openings) {
            if(SessionCache?.GetOpeningPlane(instance) is { } cached) {
                ProcessingData.OpeningPlanes[instance.UniqueId] = cached;
            } else {
                missing.Add(instance);
            }
        }

        if(missing.Count == 0) {
            return;
        }

        using var transaction = new Transaction(document);
        string transactionName = localization.GetLocalizedString("Geometry.MeasureOpeningPlanes");
        if(transaction.BIMStart(transactionName) != TransactionStatus.Started) {
            throw new InvalidOperationException(
                localization.GetLocalizedString("Geometry.MeasureOpeningPlanesStartFailed"));
        }

        try {
            foreach(var instance in missing) {
                if(ReadOptional(() => MeasureWidthPlane(instance)) is { } width) {
                    ProcessingData.OpeningPlanes[instance.UniqueId] = width;
                }
            }
        } finally {
            var status = SessionCache?.RollBackPlaneMeasurement(transaction) ?? transaction.RollBack();
            if(status != TransactionStatus.RolledBack) {
                throw new InvalidOperationException(
                    localization.GetLocalizedString("Geometry.MeasureOpeningPlanesRollbackFailed"));
            }
        }

        foreach(var instance in missing) {
            if(ProcessingData.OpeningPlanes.TryGetValue(instance.UniqueId, out var width)) {
                SessionCache?.StoreOpeningPlane(instance, width);
            }
        }
    }

    // Кеширует числовые оси и повторяемый отказ для одного хоста в пределах текущего запроса.
    public WallFrame GetWallFrame(Wall wall) {
        if(wall is null) {
            return null;
        }

        if(!_wallFrames.TryGetValue(wall.Id, out var frame)) {
            frame = ReadOptional(() => CreateWallFrame(wall));
            _wallFrames.Add(wall.Id, frame);
        }

        return frame;
    }

    // Индексирует грани один раз для всех вставок стены, не использует геометрию дверного полотна.
    public ILookup<ElementId, Face> GetRevealFaces(Wall wall) {
        if(!_reveals.TryGetValue(wall.Id, out var faces)) {
            var solids = GetSolids(wall, new[] { wall });
            faces = solids?
                .SelectMany(solid => solid.Faces
                    .Cast<Face>())
                .Select(face => (Face: face, Ids: wall.GetGeneratingElementIds(face)))
                .Where(item => item.Ids.Count == 1
                               && item.Ids
                                   .First()
                               != wall.Id)
                .ToLookup(
                    item => item.Ids
                        .First(),
                    item => item.Face);
            _reveals.Add(wall.Id, faces);
        }

        return faces;
    }

    // У бокового пересечения с зоной нижняя грань лежит в плоскости опирания и имеет ненулевую площадь.
    private static bool IsBearingSection(PlanarFace face, double elevation) {
        return face.FaceNormal.Z < 0
               && face.FaceNormal.CrossProduct(XYZ.BasisZ).GetLength() <= PluginConfig.SystemPluginConfig.DirectionEpsilon
               && Math.Abs(face.Origin.Z - elevation) <= _lengthEpsilon;
    }

    // Ближайшая точка прямой кромки находится на её конце, а у криволинейной может лежать внутри дуги.
    private static double GetSectionDistance(Face section, XYZ start, XYZ direction, Line baseline) {
        double nearest = double.PositiveInfinity;
        foreach(EdgeArray loop in section.EdgeLoops) {
            foreach(Edge edge in loop) {
                using var curve = edge.AsCurve();
                nearest = Math.Min(nearest, (curve.GetEndPoint(0) - start).DotProduct(direction));
                nearest = Math.Min(nearest, (curve.GetEndPoint(1) - start).DotProduct(direction));
                if(curve is not Line) {
                    // Revit требует заранее созданный список даже для параметра out.
                    IList<ClosestPointsPairBetweenTwoCurves> points = new List<ClosestPointsPairBetweenTwoCurves>();
                    curve.ComputeClosestPoints(baseline, true, false, false, out points);
                    foreach(var point in points) {
                        using(point) {
                            nearest = Math.Min(nearest, (point.XYZPointOnFirstCurve - start).DotProduct(direction));
                        }
                    }
                }
            }
        }

        return nearest;
    }

    // Отсеивает кандидата до чтения тел; отсутствие надёжного bbox оставляет кандидата в проверке.
    private IReadOnlyList<MaterialInterval> IntersectCandidate(Element candidate, XYZ start, XYZ end) {
        var owners = GetGeometryOwners(candidate)
            .ToList();
        var a = AsPoint(start);
        var b = AsPoint(end);
        if(owners.Contains(null)) {
            return null;
        }

        if(owners
           .All(owner => GetBounds(owner)?.Overlaps(a, b, _lengthEpsilon) == false)) {
            return Array.Empty<MaterialInterval>();
        }

        var solids = GetSolids(candidate, owners);
        if(solids is null) {
            return null;
        }

        return IntersectSolids(solids, start, end);
    }

    // Получает интервалы от начала направленного отрезка для уже отобранных замкнутых тел.
    private static IReadOnlyList<MaterialInterval> IntersectSolids(List<Solid> solids, XYZ start, XYZ end) {
        using var line = Line.CreateBound(start, end);
        using var options = new SolidCurveIntersectionOptions {
            ResultType = SolidCurveIntersectionMode.CurveSegmentsInside
        };
        var material = new List<MaterialInterval>();
        foreach(var solid in solids) {
            using var result = solid.IntersectWithCurve(line, options);
            CollectInterior(solid, line, result, material);
        }

        return MaterialInterval.Union(material);
    }

    // Возвращает только полную выборку замкнутых тел; пустые служебные оболочки Revit пропускает.
    private List<Solid> GetSolids(Element element, IReadOnlyList<Element> owners) {
        if(!_solids.TryGetValue(element.Id, out var solids)) {
            solids = new List<Solid>();
            if(!owners
                   .All(owner => CollectSolids(owner.get_Geometry(_options), solids))
               || solids.Count == 0) {
                solids = null;
            }

            _solids.Add(element.Id, solids);
        }

        return solids;
    }

    // Экземпляр уже возвращает геометрию в системе владельца, включая положение вложенных экземпляров.
    private bool CollectSolids(GeometryElement geometry, ICollection<Solid> solids) {
        if(geometry is null) {
            return true;
        }

        _geometry.Add(geometry);
        foreach(var item in geometry) {
            if(item is GeometryInstance instance
               && !CollectSolids(instance.GetInstanceGeometry(), solids)) {
                return false;
            }

            if(item is Mesh) {
                return false;
            }

            if(item is Solid solid
               && solid.Faces.Size > 0) {
                if(solid.Edges.Size == 0
                   || !(solid.Volume > 0)
                   || solid.Edges
                       .Cast<Edge>()
                       .Any(edge => edge.GetFace(0) is null || edge.GetFace(1) is null)) {
                    return false;
                }

                solids.Add(solid);
            }
        }

        return true;
    }

    // Разбивает отрезок по границам фактического тела. Ядро может отбросить короткий вход или воздушный разрыв.
    private static void CollectInterior(
        Solid solid,
        Line line,
        SolidCurveIntersection result,
        List<MaterialInterval> material) {
        var start = line.GetEndPoint(0);
        var direction = line.Direction;
        var breaks = new SortedSet<double> {
            0,
            line.Length
        };
        var entries = new SortedSet<double>();
        var exits = new SortedSet<double>();
        foreach(Face face in solid.Faces) {
            face.Intersect(line, out var points);
            using(points) {
                if(points is null) {
                    continue;
                }

                foreach(IntersectionResult point in points) {
                    double offset = (point.XYZPoint - start).DotProduct(direction);
                    breaks.Add(offset);
                    double sign = face.ComputeNormal(point.UVPoint).DotProduct(direction);
                    if(Math.Abs(sign) > PluginConfig.SystemPluginConfig.DirectionEpsilon
                       && ContainsFacePoint(face, point.XYZPoint, false)) {
                        (sign < 0
                            ? entries
                            : exits).Add(offset);
                    }
                }
            }
        }

        if(result.SegmentCount == 0
           && entries.Count == 0
           && exits.Count == 0) {
            return;
        }

        foreach(Edge edge in solid.Edges) {
            using var curve = edge.AsCurve();
            curve.Intersect(line, out var hits);
            AddBreaks(hits, start, direction, breaks);
            if(curve is Line) {
                for(int i = 0; i < 2; i++) {
                    var offset = curve.GetEndPoint(i) - start;
                    if(offset.CrossProduct(direction).GetLength() <= _lengthEpsilon) {
                        breaks.Add(offset.DotProduct(direction));
                    }
                }
            }
        }

        var inside = new List<MaterialInterval>();
        for(int i = 0; i < result.SegmentCount; i++) {
            using var extent = result.GetCurveSegmentExtents(i);
            double a = Math.Max(0, extent.StartParameter - line.GetEndParameter(0));
            double b = Math.Min(line.Length, extent.EndParameter - line.GetEndParameter(0));
            breaks.Add(a);
            breaks.Add(b);
            inside.Add(new MaterialInterval(a, b));
        }

        double left = 0;
        foreach(double right in breaks.GetViewBetween(0, line.Length)) {
            if(right - left > _lengthEpsilon) {
                double mid = (left + right) / 2;
                bool outside = HasCrossing(exits, left) || HasCrossing(entries, right);
                bool fromInside = inside
                    .Any(interval => interval.Start <= mid && mid <= interval.End);
                bool enter = HasCrossing(entries, left);
                bool leave = HasCrossing(exits, right);
                bool crossesInterior = (enter && leave) || (left == 0 && leave) || (enter && right == line.Length);
                if(!outside
                   && (fromInside || crossesInterior)
                   && IsInterior(solid, start + direction * mid)) {
                    material.Add(new MaterialInterval(left, right));
                }
            }

            left = right;
        }
    }

    // Сопоставляет практически совпавшие параметры, вычисленные кривой и гранью раздельно.
    private static bool HasCrossing(SortedSet<double> points, double offset) {
        return points.GetViewBetween(offset - _lengthEpsilon, offset + _lengthEpsilon).Count > 0;
    }

    // Ядро допускает проекцию за кромкой. У плоского многоугольника проверяем все контуры, включая отверстия.
    private static bool ContainsFacePoint(Face face, XYZ point, bool includeEdge) {
        var plane = face as PlanarFace;
        bool polygon = plane is not null;
        bool inside = false;
        foreach(EdgeArray loop in face.EdgeLoops) {
            foreach(Edge edge in loop) {
                using var curve = edge.AsCurve();
                double? distance = ReadOptional<double?>(() => curve.Distance(point));
                if(!distance.HasValue
                   || distance.Value <= _lengthEpsilon) {
                    return includeEdge;
                }

                polygon &= curve is Line;
                if(!polygon) {
                    continue;
                }

                var a = curve.GetEndPoint(0) - point;
                var b = curve.GetEndPoint(1) - point;
                double ay = a.DotProduct(plane.YVector);
                double by = b.DotProduct(plane.YVector);
                if((ay > 0) == (by > 0)) {
                    continue;
                }

                double ax = a.DotProduct(plane.XVector);
                double bx = b.DotProduct(plane.XVector);
                // Луч из проверяемой точки вдоль X меняет чётность при пересечении ребра.
                if(ax + ay / (ay - by) * (bx - ax) > 0) {
                    inside = !inside;
                }
            }
        }

        return !polygon || inside;
    }

    // Добавляет дискретные точки пересечения, возвращённые ядром Revit.
    private static void AddBreaks(
        IntersectionResultArray hits,
        XYZ start,
        XYZ direction,
        SortedSet<double> breaks) {
        using(hits) {
            if(hits is null) {
                return;
            }

            foreach(IntersectionResult hit in hits) {
                if(hit.XYZPoint is XYZ point) {
                    breaks.Add((point - start).DotProduct(direction));
                }
            }
        }
    }

    // CurveSegmentsInside включает линии на поверхности, поэтому проверяет расстояние до обрезанных граней.
    private static bool IsInterior(Solid solid, XYZ point) {
        foreach(Face face in solid.Faces) {
            using var projection = face.Project(point);
            if(projection is not null
               && projection.Distance <= _lengthEpsilon
               && ContainsFacePoint(face, projection.XYZPoint, true)) {
                return false;
            }
        }

        return true;
    }

    // Переводит восемь углов локального BoundingBoxXYZ в охватывающий мировой AABB.
    private static GeometryBounds GetWorldBounds(BoundingBoxXYZ bounds) {
        if(bounds is null
           || !bounds.IsSet
           || !bounds.Enabled
           || !HasValidBounds(bounds.Min, bounds.Max)) {
            return null;
        }

        var corners = GetWorldCorners(bounds)
            .ToArray();
        if(!corners
               .All(IsFinitePoint)) {
            return null;
        }

        return new GeometryBounds(
            new GeometryPoint(
                corners
                    .Min(p => p.X),
                corners
                    .Min(p => p.Y),
                corners
                    .Min(p => p.Z)),
            new GeometryPoint(
                corners
                    .Max(p => p.X),
                corners
                    .Max(p => p.Y),
                corners
                    .Max(p => p.Z)));
    }

    // Положение точки начала плоскости произвольно. Проекция на нормаль даёт подписанное
    // расстояние вдоль локальной оси X, в том числе для повёрнутых и зеркальных экземпляров.
    private (string Name, double Offset)? MeasureWidthPlane(FamilyInstance instance) {
        var references = instance.GetReferences(FamilyInstanceReferenceType.CenterLeftRight);
        if(references?.Count != 1
           || references[0] is not { } reference
           || reference.ElementId != instance.Id
           || reference.LinkedElementId != ElementId.InvalidElementId) {
            return null;
        }

        string name = instance.GetReferenceName(reference);
        if(string.IsNullOrEmpty(name)) {
            return null;
        }

        using var sketch = SketchPlane.Create(document, reference);
        using var plane = sketch.GetPlane();
        using var pose = instance.GetTransform();
        var normal = plane.Normal.Normalize();
        if(!pose.IsConformal
           || normal.CrossProduct(pose.BasisX.Normalize()).GetLength() > PluginConfig.SystemPluginConfig.DirectionEpsilon) {
            return null;
        }

        double offset = (plane.Origin - pose.Origin).DotProduct(normal) / pose.BasisX.DotProduct(normal);
        return IsFiniteCoordinate(offset)
            ? (name, offset)
            : null;
    }

    // Для проверки замка сохраняет подписанное смещение плоскости ширины в локальных координатах.
    internal static FamilyOriginFacts ReadFamilyOriginFacts(Document definition) {
        using var collector = new FilteredElementCollector(definition);
        var origins = new Dictionary<int, (string Name, double Offset)>();
        var axes = new[] { XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ };
        bool complete = true;
        bool widthValid = true;
        var planes = collector.OfClass(typeof(ReferencePlane))
            .Cast<ReferencePlane>()
            .ToList();
        foreach(var datum in planes) {
            if(datum.GetParamValue<int>(BuiltInParameter.DATUM_PLANE_DEFINES_ORIGIN) != 1) {
                continue;
            }

            using var plane = datum.GetPlane();
            int axis = Array.FindIndex(
                axes,
                v => plane.Normal.CrossProduct(v).GetLength() <= PluginConfig.SystemPluginConfig.DirectionEpsilon);
            if(axis < 0
               || origins.ContainsKey(axis)
               || string.IsNullOrEmpty(datum.Name)
               || !IsFinitePoint(plane.Origin)) {
                complete = false;
                widthValid &= axis != 0;
                continue;
            }

            double offset = plane.Origin.DotProduct(axes[axis]);
            origins.Add(axis, (datum.Name, offset));
            complete &= Math.Abs(offset) <= _lengthEpsilon;
        }

        (string Name, double Offset)? width = widthValid
                                              && origins.TryGetValue(0, out var x)
                                              && planes
                                                  .Count(plane => plane.Name == x.Name)
                                              == 1
            ? x
            : null;
        return new FamilyOriginFacts(
            complete && origins.Count == 3
                ? (origins[0].Name, origins[1].Name, origins[2].Name)
                : null,
            width);
    }

    // Начало X задаёт направление LocationCurve, положение по Y определяют внешние грани.
    private static WallFrame CreateWallFrame(Wall wall) {
        if(wall.WallType.Kind != WallKind.Basic
           || wall.CrossSection != WallCrossSection.Vertical
           || wall.IsStackedWallMember
           || wall.Location is not LocationCurve location
           || location.Curve is not Line line
           || Math.Abs(line.Direction.Z) > PluginConfig.SystemPluginConfig.DirectionEpsilon) {
            return null;
        }

        var origin = line.GetEndPoint(0);
        var x = new XYZ(line.Direction.X, line.Direction.Y, 0).Normalize();
        var y = XYZ.BasisZ.CrossProduct(x);
        double? exterior = GetSideOffset(wall, ShellLayerType.Exterior, origin, y);
        double? interior = GetSideOffset(wall, ShellLayerType.Interior, origin, y);
        if(!exterior.HasValue
           || !interior.HasValue) {
            return null;
        }

        double thickness = Math.Abs(exterior.Value - interior.Value);
        if(thickness <= _lengthEpsilon
           || Math.Abs(thickness - wall.Width) > _lengthEpsilon) {
            return null;
        }

        return new WallFrame(AsPoint(origin + y * ((exterior.Value + interior.Value) / 2)), x.X, x.Y, thickness);
    }

    // Несколько фрагментов одной стороны допустимы только в одной плоскости.
    private static double? GetSideOffset(Wall wall, ShellLayerType side, XYZ origin, XYZ normal) {
        double? offset = null;
        foreach(var reference in HostObjectUtils.GetSideFaces(wall, side)) {
            if(wall.GetGeometryObjectFromReference(reference) is not PlanarFace face
               || face.FaceNormal.CrossProduct(normal).GetLength() > PluginConfig.SystemPluginConfig.DirectionEpsilon) {
                return null;
            }

            double distance = (face.Origin - origin).DotProduct(normal);
            if(offset.HasValue
               && Math.Abs(distance - offset.Value) > _lengthEpsilon) {
                return null;
            }

            offset = distance;
        }

        return offset;
    }
}

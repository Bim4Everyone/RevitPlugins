using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Revit;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Struct;

using static RevitLintelsManager.Services.Revit.RevitElementRead;
using static RevitLintelsManager.Services.Geometry.RevitGeometry;

namespace RevitLintelsManager.Services.Geometry;

/// <summary>Измеряет кладку и конструкции над верхним центром проёма.</summary>
internal sealed class AboveOpeningAnalyzer(Func<Document, IGeometryReadContext> openGeometry) : IAboveOpeningAnalyzer {
    /// <summary>Измеряет материал на центральных вертикалях проёмов.</summary>
    public IReadOnlyList<AboveOpeningFacts> ReadAboveOpenings(
        IGeometryReadContext geometry,
        IReadOnlyList<ManagerOpeningSnapshot> openings,
        (IReadOnlyList<StructureCandidate> Candidates, bool Incomplete, bool MasonryIncomplete) structures,
        ElementId phaseId) {
        var results = new List<AboveOpeningFacts>(openings.Count);
        var columns = new List<OpeningProbeColumn>();
        foreach(var opening in openings) {
            var center = opening.Geometry?.SearchTopCenter
                         ?? ReadOptional(() => ReadSlabProbeCenter(geometry, opening));
            if(center is { } origin) {
                columns.Add(new OpeningProbeColumn(opening, origin));
            } else {
                results.Add(UnknownTop(opening));
            }
        }

        if(columns.Count == 0) {
            return results.AsReadOnly();
        }

        var index = new MatchColumns<OpeningProbeColumn>(columns, c => c.Origin);
        var unlocated = new HashSet<UpperStructureSource>();
        foreach(var candidate in structures.Candidates) {
            var material = (candidate.Concrete, candidate.Steel) switch {
                (true, false) => UpperStructureMaterial.Concrete,
                (false, true) => UpperStructureMaterial.Steel,
                _ => UpperStructureMaterial.Unknown
            };
            var source = new UpperStructureSource(
                null,
                candidate.UniqueId,
                candidate.Category,
                geometry,
                material: material,
                masonry: candidate.Masonry);
            AddCandidate(index, unlocated, source, candidate.Bounds);
        }

        var linkResources = new List<IDisposable>();
        try {
            bool linksComplete = AddLinkedSlabs(
                geometry.Document,
                phaseId,
                linkResources,
                (source, bounds) => AddCandidate(index, unlocated, source, bounds));
            foreach(var column in columns) {
                (var cut, var cap) = ReadHead(column);
                string id = column.Opening.Element.UniqueId;
                if(cap is not null) {
                    results.Add(new AboveOpeningFacts(
                        id, null, new UpperStructureResult([cap], _lengthEpsilon, null), cap, cut));
                    continue;
                }

                var slabs = column.Opening.Geometry.OpenTop is null
                    ? ReadSlabsAtHead(column, geometry.Document.Application.ShortCurveTolerance)
                    : [];
                if(slabs.Count > 0) {
                    results.Add(
                        new AboveOpeningFacts(
                            id, null, new UpperStructureResult(slabs, _lengthEpsilon, null), slabs[0]));
                    continue;
                }

                if(column.Opening.Geometry is { TopCenter: null, HasConflictingCut: true }) {
                    results.Add(UnknownTop(column.Opening));
                    continue;
                }

                bool upperIncomplete = structures.Incomplete || !linksComplete
                    || unlocated.Any(source => !source.Masonry && !column.Opening.IsCutWall(source.UniqueId));
                bool masonryIncomplete = structures.MasonryIncomplete
                    || unlocated.Any(source => source.Masonry && !column.Opening.IsCutWall(source.UniqueId));
                var measured = MeasureColumn(geometry, column, cut, (upperIncomplete, masonryIncomplete));
                results.Add(
                    column.Opening.Geometry.TopCenter.HasValue || measured.LimitingStructure is not null
                        ? measured
                        : UnknownTop(column.Opening));
            }
        } finally {
            foreach(var resource in linkResources) {
                resource.Dispose();
            }
        }

        return results.AsReadOnly();
    }

    // У открытого выреза замыкает контур нижней гранью стены или перекрытия на отметке откосов.
    private static (OpeningCut Cut, UpperStructureHit Structure) ReadHead(OpeningProbeColumn column) {
        var geometry = column.Opening.Geometry;
        var frame = geometry.Wall;
        var cut = geometry.Cut;
        var top = cut is null ? geometry.OpenTop : (cut.TopCenter, cut.Width, cut.Height);
        if(!top.HasValue) {
            return default;
        }

        var (center, width, height) = top.Value;
        var point = AsXyz(center);
        var along = AsXyz(frame.Along) * (width / 2);
        var across = AsXyz(frame.Normal) * (frame.Thickness / 2);
        XYZ[] corners = [
            point - along - across, point + along - across, point + along + across, point - along + across
        ];
        var footprint = corners.Select(AsPoint).ToArray();
        OpeningCut masonryCut = null;
        foreach((var candidate, var bounds) in column.Candidates) {
            if(candidate.Category is not (BuiltInCategory.OST_Walls or BuiltInCategory.OST_Floors)
               || (cut is not null && candidate.Masonry)
               || footprint.Any(corner => !bounds.Overlaps(corner, corner, _lengthEpsilon))
               || candidate.ReadHead(center, corners) is not { } head) {
                continue;
            }

            var measuredCut = cut is null
                ? new OpeningCut(
                    new AlignmentPlanes(head, frame.Along, frame.Normal, AsPoint(XYZ.BasisZ)),
                    width,
                    height + (head.Z - center.Z),
                    headFromAdjacentElement: true)
                : null;
            if(!candidate.Masonry) {
                return (measuredCut, candidate.CreateHit(0));
            }

            masonryCut ??= measuredCut;
        }

        return (masonryCut, null);
    }

    // Проецирует центральную плоскость экземпляра на середину стены и берёт отметку верха относительно уровня.
    private static GeometryPoint? ReadSlabProbeCenter(IGeometryReadContext geometry, ManagerOpeningSnapshot opening) {
        if(opening.Geometry?.Wall is not { } wall
           || geometry.Document.GetElement(opening.Element.UniqueId) is not FamilyInstance instance
           || geometry.Document.GetElement(instance.LevelId) is not Level level
           || geometry.GetWidthPlane(instance) is not { } width
           || !instance.IsExistsParam(BuiltInParameter.INSTANCE_HEAD_HEIGHT_PARAM)
           || instance.GetParam(BuiltInParameter.INSTANCE_HEAD_HEIGHT_PARAM) is not { HasValue: true } head) {
            return null;
        }

        using var pose = instance.GetTransform();
        if(pose.BasisX.Normalize().CrossProduct(AsXyz(wall.Along)).GetLength() > PluginConfig.SystemPluginConfig.DirectionEpsilon) {
            return null;
        }

        var center = wall.ToLocal(AsPoint(pose.OfPoint(new XYZ(width.Offset, 0, 0))));
        return wall.ToWorld(center.X, 0, level.ProjectElevation + head.AsDouble() - wall.Origin.Z);
    }

    // Пересекает плиту снизу вверх, чтобы отличить её нижнюю поверхность от точки внутри тела или в отверстии.
    private static List<UpperStructureHit> ReadSlabsAtHead(OpeningProbeColumn column, double reach) {
        var hits = new List<UpperStructureHit>();
        var head = AsXyz(column.Origin);
        var start = head - XYZ.BasisZ * reach;
        foreach((var candidate, var bounds) in column.Candidates) {
            if(candidate.Category != BuiltInCategory.OST_Floors
               || bounds.Min.Z > head.Z + _lengthEpsilon) {
                continue;
            }

            var end = new XYZ(head.X, head.Y, Math.Max(head.Z + reach, bounds.Max.Z) + _lengthEpsilon);
            var intervals = candidate.Intersect(start, end);
            if(intervals is null) {
                continue;
            }

            foreach(var interval in intervals) {
                if(interval.End <= reach) {
                    continue;
                }

                if(Math.Abs(interval.Start - reach) <= _lengthEpsilon) {
                    hits.Add(candidate.CreateHit(Math.Max(0, interval.Start - reach)));
                }

                break;
            }
        }

        return hits;
    }

    // При неподтверждённом верхе сохраняет неизвестную высоту кладки.
    private static AboveOpeningFacts UnknownTop(ManagerOpeningSnapshot opening) {
        string limitationKey = opening.Geometry?.LimitationKey ?? "Geometry.Limitation.MissingUpperCutCenter";
        return new AboveOpeningFacts(
            opening.Element.UniqueId,
            new CentralMasonry(null, 0, limitationKey),
            new UpperStructureResult([], _lengthEpsilon, 0));
    }

    // Использует фазу связи и её полное преобразование только для геометрии плит над проёмом.
    private bool AddLinkedSlabs(
        Document document,
        ElementId phaseId,
        ICollection<IDisposable> resources,
        Action<UpperStructureSource, GeometryBounds> addCandidate) {
        var sources = new Dictionary<Document, IGeometryReadContext>();
        using var links = new FilteredElementCollector(document).OfClass(typeof(RevitLinkInstance));
        bool complete = true;
        foreach(var link in links
                    .Cast<RevitLinkInstance>()) {
            try {
                var linked = link.GetLinkDocument();
                if(linked is null
                   || document.GetElement(link.GetTypeId()) is not RevitLinkType type
                   || !type.GetPhaseMap().TryGetValue(phaseId, out var linkedPhase)) {
                    complete = false;
                    continue;
                }

                using var toProject = link.GetTotalTransform();
                var fromProject = toProject.Inverse;
                resources.Add(fromProject);
                if(!sources.TryGetValue(linked, out var geometry)) {
                    geometry = openGeometry(linked);
                    sources.Add(linked, geometry);
                    resources.Add(geometry);
                }

                using var floors = new FilteredElementCollector(linked).OfCategory(BuiltInCategory.OST_Floors)
                    .WhereElementIsNotElementType();
                foreach(var floor in floors) {
                    if(floor.GetPhaseStatus(linkedPhase) is not (ElementOnPhaseStatus.New
                       or ElementOnPhaseStatus.Existing)) {
                        continue;
                    }

                    string id = $"{link.UniqueId}/{floor.UniqueId}";
                    var source = new UpperStructureSource(floor, id, BuiltInCategory.OST_Floors, geometry, fromProject);
                    addCandidate(source, ToProjectBounds(geometry.GetBounds(floor), toProject));
                }
            } catch(Exception exception) when(IsElementReadException(exception)) {
                complete = false;
            }
        }

        return complete;
    }

    // Ограничивает поиск проекцией рамки, включая поворот и смещение связанной модели.
    private static GeometryBounds ToProjectBounds(GeometryBounds bounds, Transform toProject) {
        if(bounds is null) {
            return null;
        }

        using var box = new BoundingBoxXYZ();
        box.Min = AsXyz(bounds.Min);
        box.Max = AsXyz(bounds.Max);
        var points = GetWorldCorners(box)
            .Select(toProject.OfPoint)
            .ToArray();
        return new GeometryBounds(
            new GeometryPoint(
                points.Min(p => p.X),
                points.Min(p => p.Y),
                points.Min(p => p.Z)),
            new GeometryPoint(
                points.Max(p => p.X),
                points.Max(p => p.Y),
                points.Max(p => p.Z)));
    }

    // Добавляет проверяемый элемент только к вертикалям, пересекающим его рамку над верхом проёма.
    private static void AddCandidate(
        MatchColumns<OpeningProbeColumn> index,
        ISet<UpperStructureSource> unlocated,
        UpperStructureSource candidate,
        GeometryBounds bounds) {
        if(bounds is null) {
            unlocated.Add(candidate);
            return;
        }

        foreach(var column in index.Within(bounds, _lengthEpsilon)) {
            if(!column.Opening.IsCutWall(candidate.UniqueId)
               && bounds.Max.Z > column.Origin.Z) {
                column.Candidates.Add((candidate, bounds));
            }
        }
    }

    // Строит общий конечный отрезок; погрешность сравнения высот ограничена ошибкой мировых координат.
    private static AboveOpeningFacts MeasureColumn(
        IGeometryReadContext geometry,
        OpeningProbeColumn column,
        OpeningCut confirmedCut,
        (bool Upper, bool Masonry) incomplete) {
        var start = AsXyz(confirmedCut?.TopCenter ?? column.Origin);
        var walls = column.Opening.CutWallIds
            .Select(id => geometry.Document.GetElement(id) as Wall)
            .ToArray();
        var boundsByWall = walls
            .Select(geometry.GetBounds)
            .ToArray();
        double wallTop = boundsByWall
                             .Max(bounds => bounds?.Max.Z)
                         ?? start.Z;
        double top = Math.Max(start.Z, wallTop);
        foreach(var candidate in column.Candidates) {
            top = Math.Max(top, candidate.Bounds.Max.Z);
        }

        var end = ProbeEnd(geometry, start, top);
        var sections = walls
            .Select((wall, i) => boundsByWall[i] is { } bounds
                ? geometry.Intersect(wall, start, end ?? ProbeEnd(geometry, start, bounds.Max.Z))
                : null)
            .ToList();
        bool hostUnavailable = sections.Count == 0 || sections.Any(part => part is null);
        var wallIntervals = sections.OfType<IReadOnlyList<MaterialInterval>>().SelectMany(part => part).ToList();
        var hits = new List<UpperStructureHit>();
        double unknownUpperFrom = incomplete.Upper ? 0 : double.PositiveInfinity;
        double unknownMasonryFrom = incomplete.Masonry ? 0 : double.PositiveInfinity;
        foreach((var candidate, var bounds) in column.Candidates) {
            var target = end ?? ProbeEnd(geometry, start, bounds.Max.Z);
            var intervals = target is null
                ? null
                : candidate.Intersect(start, target);
            if(intervals is null) {
                double lower = Math.Max(0, bounds.Min.Z - start.Z);
                if(candidate.Masonry) {
                    unknownMasonryFrom = Math.Min(unknownMasonryFrom, lower);
                } else {
                    unknownUpperFrom = Math.Min(unknownUpperFrom, lower);
                }
            } else if(candidate.Masonry) {
                wallIntervals.AddRange(intervals);
            } else if(intervals.Count > 0) {
                hits.Add(candidate.CreateHit(intervals[0].Start));
            }
        }

        double heightScale = Math.Max(1, Math.Max(Math.Abs(start.Z), Math.Abs(top)));
        double roundoff = Math.Min(_lengthEpsilon, PluginConfig.SystemPluginConfig.CoordinateRoundoffFactor * heightScale);
        var masonry = hostUnavailable
            ? new CentralMasonry(null, roundoff, "Geometry.Limitation.HostMasonryIntervalsUnavailable")
            : new CentralMasonry(MaterialInterval.Union(wallIntervals), roundoff);
        if(masonry.LengthFeet + roundoff >= unknownMasonryFrom) {
            masonry = new CentralMasonry(null, roundoff, "Geometry.Limitation.AdjoiningMasonryUnavailable");
        }

        return new AboveOpeningFacts(
            column.Opening.Element.UniqueId,
            masonry,
            new UpperStructureResult(
                hits, _lengthEpsilon, double.IsPositiveInfinity(unknownUpperFrom) ? null : unknownUpperFrom),
            confirmedCut: confirmedCut);
    }

    // Минимальная длина нужна только для создания допустимой Curve, даже при очень тонком материале.
    private static XYZ ProbeEnd(IGeometryReadContext geometry, XYZ start, double top) {
        double z = Math.Max(top, start.Z + geometry.Document.Application.ShortCurveTolerance) + _lengthEpsilon;
        var end = new XYZ(start.X, start.Y, z);
        return XYZ.IsWithinLengthLimits(end)
            ? end
            : null;
    }
}

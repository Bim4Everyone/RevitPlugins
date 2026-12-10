using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitDocumenter.Models.RoomDimensions.Geometry;
using RevitDocumenter.Models.RoomDimensions.Planning;
using RevitDocumenter.Models.RoomDimensions.Settings;

namespace RevitDocumenter.Models.RoomDimensions.Contours;

/// <summary>
/// Находит привязки косяков в семействах и к граням вырезов, проверяет их пробным размером в Revit.
/// </summary>
internal sealed class OpeningReferenceResolver {
    private const double _tolerance = 1.0 / 304.8;
    private readonly Document _document;
    private readonly View _view;
    private readonly Dictionary<ElementId, List<(Reference Reference, XYZ Origin, XYZ Normal,
        ICollection<ElementId> Ids)>> _cutFaces = new();

    public OpeningReferenceResolver(Document document, View view) {
        _document = document;
        _view = view;
    }

    public void AddDimensions(
        IReadOnlyList<(RoomRunResult Result, DimensionType Type)> plans, LayoutSettings settings) {
        var categories = new List<BuiltInCategory>();
        if(settings.DimensionWindows) {
            categories.Add(BuiltInCategory.OST_Windows);
        }
        if(settings.DimensionDoors) {
            categories.Add(BuiltInCategory.OST_Doors);
        }
        if(categories.Count == 0) {
            return;
        }

        using var collector = new FilteredElementCollector(_document, _view.Id);
        using var filter = new ElementMulticategoryFilter(categories);
        var byHost = collector.WherePasses(filter).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
            .Where(i => i.Host is Wall && !i.IsHidden(_view)).ToLookup(i => i.Host.Id);
        var sides = new List<OpeningDimensionPlanner.WallSide>();
        foreach(var (room, type) in plans) {
            sides.AddRange(GetWallSides(room, type, byHost));
        }
        var types = plans.ToDictionary(p => p.Result, p => p.Type);
        OpeningDimensionPlanner.Place(sides, (room, dimension) => VerifyChain(room, types[room], dimension));
    }

    private IEnumerable<OpeningDimensionPlanner.WallSide> GetWallSides(
        RoomRunResult room, DimensionType type, ILookup<ElementId, FamilyInstance> byHost) {
        var loop = room.Contour.Outer;
        if(loop is null) {
            yield break;
        }
        var candidates = loop.Lines.Where(l => !l.IsArc && !l.IsFiltered
            && (l.LinkSourceId is null || l.LinkSourceId == ElementId.InvalidElementId)
            && HostIds(l).Any(byHost.Contains)).ToList();
        if(candidates.Count == 0) {
            yield break;
        }
        var bases = ContourDimensionPlanner.CreateVirtualDimensions(room.Contour, room.PlanningOptions, [])
            .ToDictionary(d => d.Sources[0]);
        foreach(var line in candidates) {
            if(!bases.TryGetValue($"{loop.Index}:{line.Index}", out var basis)) {
                room.PlanningLog.Add($"Цепочка проёмов: у стены [{loop.Index}:{line.Index}] нет крайних привязок");
                continue;
            }
            var openings = new List<OpeningDimensionPlanner.Opening>();
            foreach(var instance in HostIds(line).SelectMany(id => byHost[id])) {
                if(instance.Location is not LocationPoint location
                   || !OpeningDimensionPlanner.IsWithinWallSpan(basis, Project(location.Point, basis))) {
                    continue;
                }
                try {
                    var opening = ResolveOpening(room, type, basis, line, instance);
                    if(opening != null) {
                        openings.Add(opening);
                    }
                } catch(Autodesk.Revit.Exceptions.ArgumentException ex) {
                    room.PlanningLog.Add($"Проём {instance.Id}: {ex.Message}");
                } catch(Autodesk.Revit.Exceptions.InvalidOperationException ex) {
                    room.PlanningLog.Add($"Проём {instance.Id}: {ex.Message}");
                }
            }
            if(openings.Count > 0) {
                yield return new OpeningDimensionPlanner.WallSide(room, basis, openings);
            }
        }
    }

    private OpeningDimensionPlanner.Opening ResolveOpening(
        RoomRunResult room, DimensionType type, VirtualDimension basis, ContourLine line, FamilyInstance instance) {
        if(instance.Host is not Wall wall || wall.Location is not LocationCurve { Curve: Line }) {
            return null;
        }
        var cut = GetCutAnchors(wall, instance.Id, basis);
        var family = GetFamilyAnchors(basis, instance, type);
        bool differentFromFamily = family.Count != 2 || (cut.Count == 2
            && (Math.Abs(cut[0].Coordinate - family[0].Coordinate) > _tolerance
                || Math.Abs(cut[1].Coordinate - family[1].Coordinate) > _tolerance));
        var anchors = family;
        if(cut.Count == 2 && differentFromFamily) {
            using var probeLine = VirtualDimensionBuilder.CreateLine(basis);
            var test = OpeningDimensionPlanner.GetChainAnchors(basis, cut);
            if(ProbeMatches(probeLine, test, type)) {
                anchors = cut;
            } else {
                room.PlanningLog.Add($"Проём {instance.Id}: Revit отклонил грани выреза стены");
            }
        }
        if(anchors.Count != 2) {
            room.PlanningLog.Add($"Проём {instance.Id}: не найдены две привязки внутри стены "
                                 + $"[{string.Join(", ", basis.Sources)}]");
            return null;
        }
        double width = UnitUtilsHelper.ConvertFromInternalValue(anchors[1].Coordinate - anchors[0].Coordinate);
        string source = anchors == cut ? "грани выреза стены" : "плоскости семейства";
        room.PlanningLog.Add($"Проём {instance.Id}: {source}, ширина {width:0.#} мм");
        return new OpeningDimensionPlanner.Opening(instance.Id, anchors[0], anchors[1],
            OpensIntoRoom(room.PlanningOptions, instance, line));
    }

    private List<DimensionAnchor> GetCutAnchors(Wall wall, ElementId openingId, VirtualDimension basis) {
        if(!_cutFaces.TryGetValue(wall.Id, out var faces)) {
            faces = new();
            using var options = new Options { ComputeReferences = true, View = _view };
            if(wall.get_Geometry(options) is GeometryElement geometry) {
                foreach(var solid in geometry.OfType<Solid>()) {
                    foreach(var face in solid.Faces.OfType<PlanarFace>()) {
                        if(face.Reference is not null && Math.Abs(face.FaceNormal.Z) <= 1e-4) {
                            var ids = wall.GetGeneratingElementIds(face);
                            if(ids.Count > 0) {
                                faces.Add((face.Reference, face.Origin, face.FaceNormal, ids));
                            }
                        }
                    }
                }
            }
            _cutFaces.Add(wall.Id, faces);
        }
        var anchors = faces.Where(f => f.Ids.Contains(openingId)
                                       && Math.Abs(Math.Abs(Project(f.Normal, basis)) - 1) <= 1e-4)
            .Select(f => CreateJamb(f.Reference, Project(f.Origin, basis), basis))
            .Where(a => OpeningDimensionPlanner.IsWithinWallSpan(basis, a.Coordinate))
            .OrderBy(a => a.Coordinate).ToList();
        return OuterAnchors(anchors);
    }

    private List<DimensionAnchor> GetFamilyAnchors(
        VirtualDimension basis, FamilyInstance instance, DimensionType type) {
        using var line = VirtualDimensionBuilder.CreateLine(basis);
        var boundaryRefs = (instance.GetReferences(FamilyInstanceReferenceType.Left) ?? [])
            .Concat(instance.GetReferences(FamilyInstanceReferenceType.Right) ?? []);
        var namedRefs = (instance.GetReferences(FamilyInstanceReferenceType.StrongReference) ?? [])
            .Concat(instance.GetReferences(FamilyInstanceReferenceType.WeakReference) ?? [])
            .Where(r => IsOpeningPlane(instance.GetReferenceName(r)));
        var start = basis.Anchors[0];
        var end = basis.Anchors[basis.Anchors.Count - 1];
        var named = OuterAnchors(Measure(namedRefs));
        return named.Count == 2 ? named : OuterAnchors(Measure(boundaryRefs));

        IEnumerable<DimensionAnchor> Measure(IEnumerable<Reference> references) {
            foreach(var reference in references) {
                double? coordinate = MeasureFrom(start, reference);
                // У совмещённых привязок Revit может не создать пробный размер.
                if(coordinate is null || Math.Abs(coordinate.Value - start.Coordinate) <= _tolerance) {
                    coordinate = MeasureFrom(end, reference) ?? coordinate;
                }
                if(coordinate is double value && OpeningDimensionPlanner.IsWithinWallSpan(basis, value)) {
                    yield return CreateJamb(reference, value, basis);
                }
            }
        }

        double? MeasureFrom(DimensionAnchor anchor, Reference reference) {
            return WithProbe(line, [anchor.Reference, reference], type, dimension => {
                if(dimension.Value is not double width) {
                    return null;
                }
                double midpoint = Project(dimension.Origin, basis);
                double coordinate = anchor.Coordinate + (midpoint < anchor.Coordinate ? -width : width);
                return Math.Abs(2 * midpoint - anchor.Coordinate - coordinate) <= _tolerance
                    ? coordinate : (double?) null;
            });
        }
    }

    private bool VerifyChain(RoomRunResult room, DimensionType type, VirtualDimension dimension) {
        using var line = VirtualDimensionBuilder.CreateLine(dimension);
        bool matches = ProbeMatches(line, dimension.Anchors, type);
        if(!matches) {
            room.PlanningLog.Add($"Пробный размер [{string.Join(", ", dimension.Sources)}]: "
                                 + "Revit отклонил привязки или получены другие значения");
        }
        return matches;
    }

    private bool ProbeMatches(Line line, IReadOnlyList<DimensionAnchor> anchors, DimensionType type) {
        var expected = anchors.Zip(anchors.Skip(1), (a, b) => b.Coordinate - a.Coordinate).ToList();
        return WithProbe(line, anchors.Select(a => a.Reference), type, probe => {
            var values = VirtualDimensionBuilder.GetSegmentValues(probe);
            return values.Count == expected.Count && expected.Zip(values,
                (e, actual) => actual is double value && Math.Abs(value - e) <= _tolerance).All(ok => ok);
        });
    }

    private T WithProbe<T>(Line line, IEnumerable<Reference> references, DimensionType type, Func<Dimension, T> read) {
        using var transaction = new SubTransaction(_document);
        transaction.Start();
        try {
            using var array = new ReferenceArray();
            foreach(var reference in references) {
                array.Append(reference);
            }
            var probe = _document.Create.NewDimension(_view, line, array, type);
            return probe is null ? default : read(probe);
        } catch(Autodesk.Revit.Exceptions.ArgumentException) {
            return default;
        } catch(Autodesk.Revit.Exceptions.InvalidOperationException) {
            return default;
        } finally {
            transaction.RollBack();
        }
    }

    private static IEnumerable<ElementId> HostIds(ContourLine line) {
        return new[] { line.SourceId }.Concat(line.MergedParts?.Select(p => p.SourceId) ?? [])
            .Where(id => id is not null && id != ElementId.InvalidElementId).Distinct();
    }

    private static bool IsOpeningPlane(string name) {
        return !string.IsNullOrEmpty(name)
               && (name.IndexOf("проем", StringComparison.OrdinalIgnoreCase) >= 0
                   || name.IndexOf("проём", StringComparison.OrdinalIgnoreCase) >= 0
                   || name.IndexOf("opening", StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static List<DimensionAnchor> OuterAnchors(IEnumerable<DimensionAnchor> anchors) {
        var ordered = anchors.OrderBy(a => a.Coordinate).ToList();
        if(ordered.Count < 2 || ordered[ordered.Count - 1].Coordinate - ordered[0].Coordinate <= _tolerance) {
            return [];
        }
        return [ordered[0], ordered[ordered.Count - 1]];
    }

    private static bool OpensIntoRoom(PlanningOptions options, FamilyInstance instance, ContourLine line) {
        if(instance.Category?.Id != new ElementId(BuiltInCategory.OST_Doors)) {
            return false;
        }
#if REVIT_2024_OR_GREATER
        long id = instance.Id.Value;
#else
        long id = instance.Id.IntegerValue;
#endif
        var points = options.DoorLeaves.Where(d => d.DoorId == id).SelectMany(d => d.Corners)
            .Concat(options.DoorOpeningArcs.Where(a => a.DoorId == id).SelectMany(a => a.Points)).ToList();
        if(points.Count == 0) {
            var facing = new Point2D(instance.FacingOrientation.X, instance.FacingOrientation.Y);
            return facing.Dot(line.InwardNormal) > 0;
        }
        return points.Any(p => (p - line.Segment.Start).Dot(line.InwardNormal) > _tolerance);
    }

    private static DimensionAnchor CreateJamb(Reference reference, double coordinate, VirtualDimension basis) {
        return new DimensionAnchor(reference, coordinate, basis.SourceLoopIndex, -1,
            basis.ContourPosition, basis.ContourPosition);
    }

    private static double Project(XYZ point, VirtualDimension basis) {
        return point.X * basis.Direction.X + point.Y * basis.Direction.Y;
    }
}

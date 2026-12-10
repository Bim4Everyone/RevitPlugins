using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Rules;
using RevitLintelsManager.Struct;

using static RevitLintelsManager.Services.Revit.RevitElementRead;
using static RevitLintelsManager.Services.Geometry.RevitGeometry;

namespace RevitLintelsManager.Services.Geometry;

/// <summary>Измеряет кладку и контакты у физических боковых границ проёма.</summary>
internal sealed class SideBearingAnalyzer : ISideBearingAnalyzer {
    /// <summary>Ищет ограничивающие конструкции от обеих кромок до длины опирания по правилу.</summary>
    public IReadOnlyList<OpeningBearingFacts> ReadSideBearings(
        IGeometryReadContext geometry,
        IReadOnlyList<ManagerOpeningSnapshot> openings,
        (IReadOnlyList<StructureCandidate> Candidates, bool Incomplete) structures,
        ManagerConfigSnapshot config) {
        var rules = PlacementRuleLookup.For(config);
        var rows = new List<(string Id, SideProbe Left, SideProbe Right)>();
        var probes = new List<SideProbe>();
        var hostTypes = new Dictionary<ElementId, string>();
        foreach(var opening in openings) {
            var host = opening.CutWallUniqueId is null
                ? null
                : ReadOptional(() => geometry.Document.GetElement(opening.CutWallUniqueId) as Wall);
            string type = host is null
                ? null
                : ReadOptional(() =>
                    GetCachedName(host.GetTypeId(), hostTypes, id => geometry.Document.GetElement(id)?.UniqueId));
            double? ruleMm = rules.Resolve(type, opening.WidthMm).Rule?.WallSupport;
            var left = MeasureSide(geometry, opening, host, (BearingSide.Left, ruleMm));
            var right = MeasureSide(geometry, opening, host, (BearingSide.Right, ruleMm));
            rows.Add((opening.Element.UniqueId, left, right));
            if(left.CanProbe) {
                probes.Add(left);
            }

            if(right.CanProbe) {
                probes.Add(right);
            }
        }

        var unlocated = new HashSet<string>();
        var unlocatedMasonry = new HashSet<string>();
        if(probes.Count <= 0) {
            return rows
                .Select(row => {
                    bool incomplete = structures.Incomplete
                                      || unlocated
                                          .Any(id => !row.Left.Opening.IsCutWall(id));
                    bool masonryIncomplete = unlocatedMasonry
                        .Any(id => !row.Left.Opening.IsCutWall(id));
                    return new OpeningBearingFacts(
                        row.Id,
                        row.Left.Finish(geometry, incomplete, masonryIncomplete),
                        row.Right.Finish(geometry, incomplete, masonryIncomplete));
                })
                .ToList()
                .AsReadOnly();
        }

        var index = new MatchColumns<SideProbe>(probes, probe => probe.Start.Value);
        double margin = probes
                            .Max(probe => probe.RuleFeet + probe.Thickness / 2)
                        + _lengthEpsilon;
        foreach(var candidate in structures.Candidates) {
            var bounds = candidate.Bounds;
            if(bounds is null) {
                (candidate.Masonry
                    ? unlocatedMasonry
                    : unlocated).Add(candidate.UniqueId);
                continue;
            }

            foreach(var probe in index.Within(bounds, margin)) {
                if(probe.Opening.IsCutWall(candidate.UniqueId)) {
                    continue;
                }

                if(candidate.Masonry) {
                    if(bounds.Overlaps(probe.Start.Value, probe.RuleEnd, _lengthEpsilon)) {
                        probe.AdjoiningWalls.Add(candidate);
                    }
                } else if(probe.OverlapsStructure(bounds)) {
                    var distances = geometry.ReadBearingDistances(
                        geometry.Document.GetElement(candidate.UniqueId),
                        AsXyz(probe.Start.Value),
                        AsXyz(probe.Direction.Value),
                        (probe.Thickness, probe.RuleFeet));
                    probe.Hits.Add(new BearingIntersection(candidate.Concrete, candidate.Steel, distances));
                }
            }
        }

        return rows
            .Select(row => {
                bool incomplete = structures.Incomplete
                                  || unlocated
                                      .Any(id => !row.Left.Opening.IsCutWall(id));
                bool masonryIncomplete = unlocatedMasonry
                    .Any(id => !row.Left.Opening.IsCutWall(id));
                return new OpeningBearingFacts(
                    row.Id,
                    row.Left.Finish(geometry, incomplete, masonryIncomplete),
                    row.Right.Finish(geometry, incomplete, masonryIncomplete));
            })
            .ToList()
            .AsReadOnly();
    }

    /// <inheritdoc />
    public IReadOnlyList<OpeningLintelMatch> ReadRetainedEnds(
        IGeometryReadContext geometry,
        IReadOnlyList<OpeningLintelMatch> matches,
        IReadOnlyList<EndWallSnapshot> walls,
        (string Id, int? LeftSign) family) {
        (var familyId, var leftSign) = family;
        if(leftSign is not (-1 or 1)
           || walls.Count == 0) {
            return matches;
        }

        var probes = matches
            .SelectMany(match => GetFreeEndProbes(geometry, match, familyId, leftSign.Value))
            .ToList();
        if(probes.Count == 0) {
            return matches;
        }

        var index = new MatchColumns<EndProbe>(probes, probe => probe.Point);
        foreach(var wall in walls) {
            var bounds = wall.Bounds;
            if(bounds is null) {
                continue;
            }

            foreach(var probe in index.Within(bounds, _lengthEpsilon)) {
                var point = probe.Point;
                if(probe.Match.Opening.IsCutWall(wall.UniqueId)
                   || probe.InConcreteWall
                   || (probe.InOrdinaryWall
                       && !wall.Concrete)
                   || !bounds.Overlaps(point, point, _lengthEpsilon)) {
                    continue;
                }

                var intervals = ReadSideIntervals(
                    geometry,
                    geometry.Document.GetElement(wall.UniqueId),
                    bounds,
                    (probe.Start, probe.Direction));
                if(intervals?
                       .Any(interval => interval.Start + _lengthEpsilon < probe.BearingFeet
                                        && interval.End + _lengthEpsilon >= probe.BearingFeet)
                   == true) {
                    probe.InConcreteWall = wall.Concrete;
                    probe.InOrdinaryWall |= !wall.Concrete;
                }
            }
        }

        var retained = probes
            .Where(probe => probe.InOrdinaryWall && !probe.InConcreteWall)
            .GroupBy(probe => probe.Match)
            .ToDictionary(
                group => group.Key,
                group => group
                    .Aggregate(
                        RetainedLintelEnds.None,
                        (ends, probe) => ends | probe.End));
        return matches
            .Select(match => retained.TryGetValue(match, out var ends)
                ? new OpeningLintelMatch(match, ends)
                : match)
            .ToList()
            .AsReadOnly();
    }

    // Строит отрезки от фактических кромок пролёта до концов, выходящих за торец стены-хоста.
    private IEnumerable<EndProbe> GetFreeEndProbes(
        IGeometryReadContext geometry,
        OpeningLintelMatch match,
        string familyId,
        int leftSign) {
        var lintel = match.Lintel;
        if(match.State is not (MatchState.Confirmed or MatchState.Shifted)
           || lintel?.Element.FamilyUniqueId != familyId
           || lintel.Geometry?.Anchor is not { } anchor
           || match.Opening?.Geometry?.Cut?.TargetPlanes is not { } planes
           || lintel.OpeningWidthMm is not double width
           || !CalculationNumbers.IsFinite(width)
           || width <= 0) {
            yield break;
        }

        var target = new LintelTarget(planes, leftSign);
        if(target.GetPhysicalLeft(lintel.Geometry.Placement) is null) {
            yield break;
        }

        var host = ReadOptional(() => geometry.Document.GetElement(match.Opening.CutWallUniqueId) as Wall);
        var bounds = geometry.GetBounds(host);
        if(bounds is null) {
            yield break;
        }

        var left = AsXyz(anchor.CenterNormal) * leftSign;
        var center = AsXyz(anchor.Center);
        foreach((var end, var bearing, var axis) in new[] {
                    (RetainedLintelEnds.Left, lintel.LeftBearingMm, left),
                    (RetainedLintelEnds.Right, lintel.RightBearingMm, -left)
                }) {
            if(bearing is not double mm
               || !CalculationNumbers.IsFinite(mm)
               || mm <= 0) {
                continue;
            }

            double length = ToInternalLength(mm);
            var start = AsPoint(center + axis * ToInternalLength(width / 2));
            var direction = AsPoint(axis);
            var hostIntervals = ReadCutWallIntervals(geometry, match.Opening, (host, bounds), (start, direction));
            if(hostIntervals?
                   .All(part => part.Interval.End + _lengthEpsilon < length)
               == true) {
                yield return new EndProbe(match, end, start, direction, length);
            }
        }
    }

    // Начало на верхней кромке фактического выреза; направление не зависит от отражения вставленного семейства.
    private SideProbe MeasureSide(
        IGeometryReadContext geometry,
        ManagerOpeningSnapshot opening,
        Wall host,
        (BearingSide Side, double? RuleMm) bearing) {
        (var side, var ruleMm) = bearing;
        var cut = opening.Geometry?.Cut;
        var frame = opening.Geometry?.Wall;
        var top = opening.Geometry?.OpenTop;
        if((cut is null && !top.HasValue)
           || frame is null) {
            return new SideProbe(side, opening, null, null, () => null, ruleMm, 0);
        }

        var direction = AsXyz(frame.Along)
                        * (side == BearingSide.Left
                            ? -1
                            : 1);
        double width = cut?.Width ?? top.Value.Width;
        var start = AsXyz(cut?.TopCenter ?? top.Value.Center) + direction * (width / 2);
        if(top.HasValue || cut?.HeadFromAdjacentElement == true) {
            // Проверяем опирание внутри откоса чуть ниже стыка с верхним элементом.
            double jambHeight = cut?.Height ?? top.Value.JambHeight;
            start -= XYZ.BasisZ * Math.Min(jambHeight / 2, geometry.Document.Application.ShortCurveTolerance);
        }

        var bounds = geometry.GetBounds(host);
        double scale = Math.Max(1, Math.Max(Math.Abs(start.X), Math.Abs(start.Y)));
        if(bounds is not null) {
            scale = Math.Max(
                scale,
                Math.Max(
                    Math.Max(Math.Abs(bounds.Min.X), Math.Abs(bounds.Max.X)),
                    Math.Max(Math.Abs(bounds.Min.Y), Math.Abs(bounds.Max.Y))));
        }

        double roundoff = Math.Min(_lengthEpsilon, PluginConfig.SystemPluginConfig.CoordinateRoundoffFactor * scale);
        return new SideProbe(
            side,
            opening,
            AsPoint(start),
            AsPoint(direction),
            () => ReadCutWallIntervals(geometry, opening, (host, bounds), (AsPoint(start), AsPoint(direction))),
            ruleMm,
            roundoff);
    }

    // Сохраняет владельца каждого участка кладки у общей кромки проёма.
    private List<WallMaterialInterval> ReadCutWallIntervals(
        IGeometryReadContext geometry,
        ManagerOpeningSnapshot opening,
        (Wall Element, GeometryBounds Bounds) host,
        (GeometryPoint Origin, GeometryPoint Axis) ray) {
        var intervals = ReadSideIntervals(geometry, host.Element, host.Bounds, ray);
        if(intervals is null) {
            return null;
        }

        var all = intervals
            .Select(interval => new WallMaterialInterval(opening.CutWallUniqueId, interval))
            .ToList();
        foreach(string id in opening.Geometry.AdditionalCutWallIds) {
            var wall = geometry.Document.GetElement(id) as Wall;
            var part = ReadSideIntervals(geometry, wall, geometry.GetBounds(wall), ray);
            if(part is null) {
                return null;
            }

            all.AddRange(
                part
                    .Select(interval => new WallMaterialInterval(id, interval)));
        }

        return all;
    }

    // Дальняя проекция рамки ограничивает конечный отрезок. В длину материала входит только внутренность Solid.
    internal static IReadOnlyList<MaterialInterval> ReadSideIntervals(
        IGeometryReadContext geometry,
        Element element,
        GeometryBounds bounds,
        (GeometryPoint Origin, GeometryPoint Axis) ray) {
        if(bounds is null) {
            return null;
        }

        (var origin, var axis) = ray;
        double x = axis.X >= 0
            ? bounds.Max.X
            : bounds.Min.X;
        double y = axis.Y >= 0
            ? bounds.Max.Y
            : bounds.Min.Y;
        double far = (x - origin.X) * axis.X + (y - origin.Y) * axis.Y;
        var start = AsXyz(origin);
        double length = Math.Max(geometry.Document.Application.ShortCurveTolerance, far) + _lengthEpsilon;
        return geometry.Intersect(element, start, start + AsXyz(axis) * length);
    }
}

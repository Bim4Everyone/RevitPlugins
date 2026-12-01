using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using RevitLintelsManager.Models.Configs;

using static RevitLintelsManager.Models.RevitElementRead;
using static RevitLintelsManager.Models.RevitGeometry;

namespace RevitLintelsManager.Models;

/// <summary>Измеряет кладку и контакты у физических боковых границ проёма.</summary>
internal sealed class SideBearingAnalyzer : ISideBearingAnalyzer {
    private sealed class EndProbe(OpeningLintelMatch match, RetainedLintelEnds end,
        GeometryPoint start, GeometryPoint direction, double bearingFeet) {
        public OpeningLintelMatch Match { get; } = match;
        public RetainedLintelEnds End { get; } = end;
        public GeometryPoint Start { get; } = start;
        public GeometryPoint Direction { get; } = direction;
        public double BearingFeet { get; } = bearingFeet;
        public GeometryPoint Point { get; } = AsPoint(AsXyz(start) + AsXyz(direction) * bearingFeet);
        public bool InOrdinaryWall { get; set; }
        public bool InConcreteWall { get; set; }
    }

    private sealed class SideProbe(BearingSide side, ManagerOpeningSnapshot opening, GeometryPoint? start, GeometryPoint? direction,
        Func<ContinuousMaterial> readHost, double? ruleMm, double roundoffFeet) {
        public ManagerOpeningSnapshot Opening { get; } = opening;
        public GeometryPoint? Start { get; } = start;
        public GeometryPoint? Direction { get; } = direction;
        public bool CanProbe => Start.HasValue && Direction.HasValue && ruleMm.HasValue;
        public double RuleFeet => ToInternalLength(ruleMm.Value);
        public double Thickness => Opening.Geometry.Wall.Thickness;
        public GeometryPoint RuleEnd => AsPoint(AsXyz(Start.Value) + AsXyz(Direction.Value) * RuleFeet);
        public List<BearingIntersection> Hits { get; } = [];
        public List<StructureCandidate> AdjoiningWalls { get; } = [];

        /// <summary>Учитывает поперечный размер зоны ЖБ и металла при любой ориентации стены.</summary>
        public bool OverlapsStructure(GeometryBounds bounds) {
            var start = Start.Value;
            var end = RuleEnd;
            double dx = Math.Abs(Direction.Value.Y) * Thickness / 2;
            double dy = Math.Abs(Direction.Value.X) * Thickness / 2;
            return bounds.Overlaps(
                new GeometryPoint(Math.Min(start.X, end.X) - dx, Math.Min(start.Y, end.Y) - dy, start.Z),
                new GeometryPoint(Math.Max(start.X, end.X) + dx, Math.Max(start.Y, end.Y) + dy, start.Z),
                _lengthEpsilon);
        }

        /// <summary>Проверяет непрерывную кладку только на стороне без ограничивающей конструкции.</summary>
        public SideBearingFacts Finish(IGeometryReadContext geometry, bool incomplete, bool masonryIncomplete) =>
            new(side, ruleMm, roundoffFeet, Hits, incomplete, () => ReadMasonry(geometry, masonryIncomplete));

        private ContinuousMaterial ReadMasonry(IGeometryReadContext geometry, bool incomplete) {
            var host = readHost();
            if(host.LengthFeet is not double length || length + roundoffFeet >= RuleFeet) {
                return host;
            }
            var intervals = new List<MaterialInterval>(host.Intervals);
            foreach(var wall in AdjoiningWalls) {
                var part = ReadSideIntervals(geometry, geometry.Document.GetElement(wall.UniqueId), wall.Bounds,
                    Start.Value, Direction.Value);
                if(part is null) {
                    incomplete = true;
                } else {
                    intervals.AddRange(part);
                }
            }
            var masonry = AdjoiningWalls.Count == 0 ? host
                : new ContinuousMaterial(MaterialInterval.Union(intervals), host.MinimumMm, roundoffFeet);
            return incomplete && masonry.LengthFeet + roundoffFeet < RuleFeet
                ? new ContinuousMaterial(null, host.MinimumMm, roundoffFeet, "Не удалось измерить примыкающую кладку.")
                : masonry;
        }
    }

    /// <summary>Ищет ограничивающие конструкции от обеих кромок до длины опирания по правилу.</summary>
    public IReadOnlyList<OpeningBearingFacts> ReadSideBearings(IGeometryReadContext geometry,
        IReadOnlyList<ManagerOpeningSnapshot> openings,
        IReadOnlyList<StructureCandidate> candidates, bool catalogIncomplete, ManagerConfigSnapshot config) {
        var rules = PlacementRuleLookup.For(config);
        var rows = new List<(string Id, SideProbe Left, SideProbe Right)>();
        var probes = new List<SideProbe>();
        var hostTypes = new Dictionary<ElementId, string>();
        foreach(var opening in openings) {
            var host = opening.CutWallUniqueId is null ? null
                : ReadOptional(() => geometry.Document.GetElement(opening.CutWallUniqueId) as Wall);
            string type = host is null ? null : ReadOptional(() =>
                GetCachedName(host.GetTypeId(), hostTypes, id => geometry.Document.GetElement(id)?.UniqueId));
            double? ruleMm = rules.Resolve(type, opening.WidthMm).Rule?.WallSupport;
            var left = MeasureSide(geometry, opening, host, BearingSide.Left, config.MinimalBearingMm, ruleMm);
            var right = MeasureSide(geometry, opening, host, BearingSide.Right, config.MinimalBearingMm, ruleMm);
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
        if(probes.Count > 0) {
            var index = new MatchColumns<SideProbe>(probes, probe => probe.Start.Value);
            double margin = probes.Max(probe => probe.RuleFeet + probe.Thickness / 2) + _lengthEpsilon;
            foreach(var candidate in candidates) {
                var bounds = candidate.Bounds;
                if(bounds is null) {
                    (candidate.Masonry ? unlocatedMasonry : unlocated).Add(candidate.UniqueId);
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
                        var distances = geometry.ReadBearingDistances(geometry.Document.GetElement(candidate.UniqueId),
                            AsXyz(probe.Start.Value), AsXyz(probe.Direction.Value), probe.Thickness, probe.RuleFeet);
                        probe.Hits.Add(new BearingIntersection(candidate.Concrete, candidate.Steel, distances));
                    }
                }
            }
        }

        return rows.Select(row => {
            bool incomplete = catalogIncomplete || unlocated.Any(id => !row.Left.Opening.IsCutWall(id));
            bool masonryIncomplete = unlocatedMasonry.Any(id => !row.Left.Opening.IsCutWall(id));
            return new OpeningBearingFacts(row.Id, row.Left.Finish(geometry, incomplete, masonryIncomplete),
                row.Right.Finish(geometry, incomplete, masonryIncomplete));
        }).ToList().AsReadOnly();
    }

    /// <inheritdoc />
    public IReadOnlyList<OpeningLintelMatch> ReadRetainedEnds(IGeometryReadContext geometry,
        IReadOnlyList<OpeningLintelMatch> matches, IReadOnlyList<EndWallSnapshot> walls, string familyId, int? leftSign) {
        if(leftSign is not (-1 or 1) || walls.Count == 0) {
            return matches;
        }
        var probes = matches.SelectMany(match => GetFreeEndProbes(geometry, match, familyId, leftSign.Value)).ToList();
        if(probes.Count == 0) {
            return matches;
        }
        var index = new MatchColumns<EndProbe>(probes, probe => probe.Point);
        foreach(var wall in walls) {
            var bounds = wall._bounds;
            if(bounds is null) {
                continue;
            }
            foreach(var probe in index.Within(bounds, _lengthEpsilon)) {
                var point = probe.Point;
                if(probe.Match.Opening.IsCutWall(wall._uniqueId) || probe.InConcreteWall
                    || (probe.InOrdinaryWall && !wall._concrete) || !bounds.Overlaps(point, point, _lengthEpsilon)) {
                    continue;
                }
                var intervals = ReadSideIntervals(geometry, geometry.Document.GetElement(wall._uniqueId), bounds,
                    probe.Start, probe.Direction);
                if(intervals?.Any(interval => interval.Start + _lengthEpsilon < probe.BearingFeet
                    && interval.End + _lengthEpsilon >= probe.BearingFeet) == true) {
                    probe.InConcreteWall = wall._concrete;
                    probe.InOrdinaryWall |= !wall._concrete;
                }
            }
        }

        var retained = probes.Where(probe => probe.InOrdinaryWall && !probe.InConcreteWall)
            .GroupBy(probe => probe.Match)
            .ToDictionary(group => group.Key, group => group.Aggregate(RetainedLintelEnds.None,
                (ends, probe) => ends | probe.End));
        return matches.Select(match => retained.TryGetValue(match, out var ends)
            ? new OpeningLintelMatch(match, ends) : match).ToList().AsReadOnly();
    }

    // Строит отрезки от фактических кромок пролёта до концов, выходящих за торец стены-хоста.
    private IEnumerable<EndProbe> GetFreeEndProbes(IGeometryReadContext geometry, OpeningLintelMatch match,
        string familyId, int leftSign) {
        var lintel = match.Lintel;
        if(match.State is not (MatchState.Confirmed or MatchState.Shifted)
            || lintel?.Element.FamilyUniqueId != familyId
            || lintel.Geometry?.Anchor is not { } anchor
            || match.Opening?.Geometry?.Cut?.TargetPlanes is not { } planes
            || lintel.OpeningWidthMm is not double width || !CalculationNumbers.IsFinite(width) || width <= 0) {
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
        foreach(var (end, bearing, axis) in new[] {
            (RetainedLintelEnds.Left, lintel.LeftBearingMm, left),
            (RetainedLintelEnds.Right, lintel.RightBearingMm, -left)
        }) {
            if(bearing is not double mm || !CalculationNumbers.IsFinite(mm) || mm <= 0) {
                continue;
            }
            double length = ToInternalLength(mm);
            var start = AsPoint(center + axis * ToInternalLength(width / 2));
            var direction = AsPoint(axis);
            var hostIntervals = ReadCutWallIntervals(geometry, match.Opening, host, bounds, start, direction);
            if(hostIntervals?.All(interval => interval.End + _lengthEpsilon < length) == true) {
                yield return new EndProbe(match, end, start, direction, length);
            }
        }
    }

    // Начало на верхней кромке фактического выреза; направление не зависит от отражения вставленного семейства.
    private SideProbe MeasureSide(IGeometryReadContext geometry, ManagerOpeningSnapshot opening, Wall host,
        BearingSide side, double minimumMm, double? ruleMm) {
        var cut = opening.Geometry?.Cut;
        var frame = opening.Geometry?.Wall;
        var top = opening.Geometry?.OpenTop;
        if((cut is null && !top.HasValue) || frame is null) {
            string reason = opening.Geometry?.Limitation ?? "Не определена кромка выреза или ось стены.";
            var missing = new ContinuousMaterial(null, minimumMm, 0, reason);
            return new SideProbe(side, opening, null, null, () => missing, ruleMm, 0);
        }
        var direction = AsXyz(frame.Along) * (side == BearingSide.Left ? -1 : 1);
        double width = cut?.Width ?? top.Value.Width;
        var start = AsXyz(cut?.TopCenter ?? top.Value.Center) + direction * (width / 2);
        if(top is { } openTop) {
            // Проверяем откос чуть ниже открытого верха, внутри материала, а не вдоль верхней поверхности.
            start -= XYZ.BasisZ * Math.Min(openTop.JambHeight / 2, geometry.Document.Application.ShortCurveTolerance);
        }
        var bounds = geometry.GetBounds(host);
        double scale = Math.Max(1, Math.Max(Math.Abs(start.X), Math.Abs(start.Y)));
        if(bounds is not null) {
            scale = Math.Max(scale, Math.Max(Math.Max(Math.Abs(bounds.Min.X), Math.Abs(bounds.Max.X)),
                Math.Max(Math.Abs(bounds.Min.Y), Math.Abs(bounds.Max.Y))));
        }
        double roundoff = Math.Min(_lengthEpsilon, SystemPluginConfig._coordinateRoundoffFactor * scale);
        ContinuousMaterial ReadHost() {
            var intervals = ReadCutWallIntervals(geometry, opening, host, bounds, AsPoint(start), AsPoint(direction));
            return new ContinuousMaterial(intervals, minimumMm, roundoff,
                intervals is null ? "Не удалось измерить тело стены от кромки выреза." : null);
        }
        return new SideProbe(side, opening, AsPoint(start), AsPoint(direction), ReadHost, ruleMm, roundoff);
    }

    // Учитывает материал каждой части стены у общей кромки проёма.
    private IReadOnlyList<MaterialInterval> ReadCutWallIntervals(IGeometryReadContext geometry, ManagerOpeningSnapshot opening,
        Wall host, GeometryBounds bounds, GeometryPoint start, GeometryPoint direction) {
        var intervals = ReadSideIntervals(geometry, host, bounds, start, direction);
        if(intervals is null || opening.Geometry._additionalCutWallIds.Count == 0) {
            return intervals;
        }
        var all = new List<MaterialInterval>(intervals);
        foreach(string id in opening.Geometry._additionalCutWallIds) {
            var wall = geometry.Document.GetElement(id) as Wall;
            var part = ReadSideIntervals(geometry, wall, geometry.GetBounds(wall), start, direction);
            if(part is null) {
                return null;
            }
            all.AddRange(part);
        }
        return MaterialInterval.Union(all);
    }

    // Дальняя проекция рамки ограничивает конечный отрезок. В длину материала входит только внутренность Solid.
    private static IReadOnlyList<MaterialInterval> ReadSideIntervals(IGeometryReadContext geometry, Element element,
        GeometryBounds bounds, GeometryPoint origin, GeometryPoint axis) {
        if(bounds is null) {
            return null;
        }
        double x = axis.X >= 0 ? bounds.Max.X : bounds.Min.X;
        double y = axis.Y >= 0 ? bounds.Max.Y : bounds.Min.Y;
        double far = (x - origin.X) * axis.X + (y - origin.Y) * axis.Y;
        var start = AsXyz(origin);
        double length = Math.Max(geometry.Document.Application.ShortCurveTolerance, far) + _lengthEpsilon;
        return geometry.Intersect(element, start, start + AsXyz(axis) * length);
    }
}

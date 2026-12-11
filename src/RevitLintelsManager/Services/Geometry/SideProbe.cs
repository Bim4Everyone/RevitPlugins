using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Struct;

using static RevitLintelsManager.Services.Geometry.RevitGeometry;

namespace RevitLintelsManager.Services.Geometry;

internal sealed class SideProbe(
    BearingSide side,
    ManagerOpeningSnapshot opening,
    GeometryPoint? start,
    GeometryPoint? direction,
    Func<List<WallMaterialInterval>> readHost,
    double? ruleMm,
    double roundoffFeet) {
    private static readonly double _adjoiningWallGapLimitFeet =
        ToInternalLength(PluginConfig.SystemPluginConfig.AdjoiningWallGapLimitMm);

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
    public SideBearingFacts Finish(IGeometryReadContext geometry, bool incomplete, bool masonryIncomplete) {
        return new SideBearingFacts(
            side,
            ruleMm,
            roundoffFeet,
            Hits,
            incomplete,
            () => ReadMasonry(geometry, masonryIncomplete));
    }

    // Измеряет кладку стен выреза и при необходимости продолжает её по примыкающим стенам.
    private ContinuousMaterial ReadMasonry(IGeometryReadContext geometry, bool incomplete) {
        var intervals = readHost();
        if(intervals is null) {
            string limitationKey = Start.HasValue
                ? "Geometry.Limitation.MasonryFromCutEdgeUnavailable"
                : Opening.Geometry?.LimitationKey ?? "Geometry.Limitation.CutEdgeOrWallAxisUnavailable";
            return new ContinuousMaterial(null, roundoffFeet, limitationKey);
        }

        var host = MeasureMasonry(intervals);
        if(host.LengthFeet + roundoffFeet >= RuleFeet) {
            return host;
        }

        foreach(var wall in AdjoiningWalls) {
            var part = SideBearingAnalyzer.ReadSideIntervals(
                geometry,
                geometry.Document.GetElement(wall.UniqueId),
                wall.Bounds,
                (Start.Value, Direction.Value));
            if(part is null) {
                incomplete = true;
            } else {
                intervals.AddRange(
                    part
                        .Select(interval => new WallMaterialInterval(wall.UniqueId, interval)));
            }
        }

        var masonry = AdjoiningWalls.Count == 0
            ? host
            : MeasureMasonry(intervals);
        return incomplete && masonry.LengthFeet + roundoffFeet < RuleFeet
            ? new ContinuousMaterial(null, roundoffFeet, "Geometry.Limitation.AdjoiningMasonryUnavailable")
            : masonry;
    }

    // Продолжает опирание через зазор ниже предела, когда кромки принадлежат разным стенам.
    private ContinuousMaterial MeasureMasonry(List<WallMaterialInterval> intervals) {
        bool CanBridgeGap(double end, double start) =>
            start - end + roundoffFeet < _adjoiningWallGapLimitFeet
            && intervals
                .Any(next => next.Interval.Start == start
                             && (end == 0
                                 ? next.WallId != Opening.CutWallUniqueId
                                 : intervals
                                     .Any(previous => previous.Interval.End == end && previous.WallId != next.WallId)));

        return new ContinuousMaterial(
            MaterialInterval.Union(
                intervals
                    .Select(part => part.Interval)),
            roundoffFeet,
            canBridgeGap: CanBridgeGap);
    }
}

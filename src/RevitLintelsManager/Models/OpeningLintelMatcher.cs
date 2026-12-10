using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Geometry;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Сопоставляет числовые плоскости одного поколения анализа в координатах исходного документа.</summary>
internal static class OpeningLintelMatcher {
    /// <summary>Пересопоставляет только связанных кандидатов в старой и новой окрестностях правки.</summary>
    internal static IReadOnlyList<OpeningLintelMatch> Update(
        (ProcessingReadData Data, IReadOnlyList<OpeningLintelMatch> Rows) previous,
        (IReadOnlyList<ManagerOpeningSnapshot> Openings, IReadOnlyList<ManagerLintelSnapshot> Lintels) snapshots,
        ISet<long> changed,
        Search search) {
        if(changed.Count == 0) {
            return previous.Rows;
        }

        (var openings, var lintels) = snapshots;
        var oldOpenings = previous.Data.MatchOpenings
            .Where(o => changed.Contains(o.Element.Information.ElementId.Value));
        var newOpenings = openings
            .Where(o => changed.Contains(o.Element.Information.ElementId.Value));
        var oldLintels = previous.Data.MatchLintels
            .Where(l => changed.Contains(l.Element.Information.ElementId.Value))
            .ToDictionary(l => l.Element.UniqueId);
        var newLintels = lintels
            .Where(l => changed.Contains(l.Element.Information.ElementId.Value))
            .ToDictionary(l => l.Element.UniqueId);
        if(!oldOpenings
               .Any()
           && !newOpenings
               .Any()
           && oldLintels.Count == newLintels.Count
           && oldLintels
               .All(pair => newLintels.TryGetValue(pair.Key, out var current)
                            && SameAnchor(pair.Value.Geometry, current.Geometry))) {
            return previous.Rows
                .Select(row =>
                    row.Lintel is { } lintel && newLintels.TryGetValue(lintel.Element.UniqueId, out var current)
                        ? new OpeningLintelMatch(
                            row.Opening,
                            current,
                            row.State,
                            row.Contacts,
                            row.LimitationKey,
                            row.Conflict)
                        : row)
                .ToList();
        }

        var centers = openings
            .Select(o => (o.Element.UniqueId, o.Geometry?.SearchPlanes?.Center, Opening: true))
            .Concat(
                lintels
                    .Select(l => (l.Element.UniqueId, l.Geometry?.Anchor?.Center, Opening: false)))
            .ToList();
        var starts = oldOpenings
            .Concat(newOpenings)
            .Select(o => (o.Element.UniqueId, o.Geometry?.SearchPlanes?.Center, Opening: true))
            .Concat(
                oldLintels.Values
                    .Concat(newLintels.Values)
                    .Select(l => (l.Element.UniqueId, l.Geometry?.Anchor?.Center, Opening: false)))
            .ToList();
        // Без ограниченной позиции изменение может влиять на любую пару. Геометрию экземпляров повторно не читаем.
        if(starts
           .Concat(centers)
           .Any(item => !item.Center.HasValue)) {
            return Match(snapshots, search, false);
        }

        var openingIndex = new MatchColumns<(string UniqueId, GeometryPoint? Center, bool Opening)>(
            centers
                .Where(c => c.Opening),
            c => c.Center.Value);
        var lintelIndex = new MatchColumns<(string UniqueId, GeometryPoint? Center, bool Opening)>(
            centers
                .Where(c => !c.Opening),
            c => c.Center.Value);
        var queue = new Queue<(string UniqueId, GeometryPoint? Center, bool Opening)>(starts);
        var affected = starts
            .Select(item => item.UniqueId)
            .ToHashSet();
        double margin = RevitGeometry.ToInternalLength(search.Limits.SearchMm) * Math.Sqrt(3) + search.Epsilon;
        while(queue.Count > 0) {
            var item = queue.Dequeue();
            var point = item.Center.Value;
            var index = item.Opening
                ? lintelIndex
                : openingIndex;
            foreach(var next in index.Within(new GeometryBounds(point, point), margin)) {
                if(Math.Abs(point.Z - next.Center.Value.Z) <= margin
                   && affected.Add(next.UniqueId)) {
                    queue.Enqueue(next);
                }
            }
        }

        var affectedOpenings = openings
            .Where(o => affected.Contains(o.Element.UniqueId))
            .ToList();
        var affectedLintels = lintels
            .Where(l => affected.Contains(l.Element.UniqueId))
            .ToList();
        var updated = Match((affectedOpenings, affectedLintels), search, false);
        return ReplaceAffectedRows(previous.Rows, updated, affected);
    }

    // Метод заменяет затронутые строки и сохраняет порядок остальных.
    private static IReadOnlyList<OpeningLintelMatch> ReplaceAffectedRows(
        IReadOnlyList<OpeningLintelMatch> rows,
        IReadOnlyList<OpeningLintelMatch> updated,
        ISet<string> affected) {
        var replacements = updated
            .SelectMany(row => new[] { row.Opening?.Element.UniqueId, row.Lintel?.Element.UniqueId }
                .Where(id => id is not null)
                .Select(id => (Id: id, Row: row)))
            .ToDictionary(item => item.Id, item => item.Row);
        var result = new List<OpeningLintelMatch>();
        var emitted = new HashSet<OpeningLintelMatch>();
        foreach(var row in rows) {
            string opening = row.Opening?.Element.UniqueId;
            string lintel = row.Lintel?.Element.UniqueId;
            if(!affected.Contains(opening)
               && !affected.Contains(lintel)) {
                result.Add(row);
                continue;
            }

            if(opening is not null
               && replacements.TryGetValue(opening, out var left)
               && emitted.Add(left)) {
                result.Add(left);
            }

            if(lintel is not null
               && replacements.TryGetValue(lintel, out var right)
               && emitted.Add(right)) {
                result.Add(right);
            }
        }

        result.AddRange(
            updated
                .Where(emitted.Add));
        return result;
    }

    // Изменение параметров экземпляра при прежней привязке сохраняет все контакты графа.
    private static bool SameAnchor(GeometryFacts previous, GeometryFacts current) {
        var a = previous?.Anchor;
        var b = current?.Anchor;
        return a is null || b is null
            ? a == b && previous?.LimitationKey == current?.LimitationKey
            : a.Center.Equals(b.Center)
              && a.CenterNormal.Equals(b.CenterNormal)
              && a.LongitudinalNormal.Equals(b.LongitudinalNormal)
              && a.HeightNormal.Equals(b.HeightNormal);
    }

    /// <summary>Ищет пары в пределах трёх локальных отклонений.</summary>
    public static IReadOnlyList<OpeningLintelMatch> Match(
        (IReadOnlyList<ManagerOpeningSnapshot> Openings, IReadOnlyList<ManagerLintelSnapshot> Lintels) snapshots,
        Search search,
        bool catalogIncomplete) {
        (var openings, var lintels) = snapshots;
        var graph = new OpeningLintelGraph(openings, lintels, search.Epsilon);
        if(catalogIncomplete) {
            return graph.Resolve(true);
        }

        var index = new MatchColumns<ManagerLintelSnapshot>(
            lintels
                .Where(l => l.Geometry?.Anchor is not null),
            l => l.Geometry.Anchor.Center);
        // Сфера вокруг куба трёх локальных допусков охватывает его при любом повороте стены.
        double margin = RevitGeometry.ToInternalLength(search.Limits.SearchMm) * Math.Sqrt(3) + search.Epsilon;
        bool unknownAnchor = false;
        foreach(var lintel in lintels
                    .Where(l => l.Geometry?.Anchor is null)) {
            graph.MarkIncomplete(
                lintel.Element.UniqueId,
                lintel.Geometry?.LimitationKey ?? "Manager.MatchLimitation.LintelPlanesUnavailable");
            unknownAnchor = true;
        }

        foreach(var opening in openings) {
            string id = opening.Element.UniqueId;
            var geometry = opening.Geometry;
            var target = geometry?.Cut?.TargetPlanes;
            if(target is null) {
                continue;
            }

            if(unknownAnchor) {
                graph.MarkIncomplete(id, "Manager.MatchLimitation.IncompleteLintelLocations");
            }

            var center = target.Center;
            foreach(var lintel in index.Within(new GeometryBounds(center, center), margin)) {
                var actual = lintel.Geometry.Anchor;
                if(Math.Abs(actual.Center.Z - center.Z) <= margin) {
                    var deviation = new PlaneDeviation(target, actual, search.Limits);
                    if(deviation.InRange) {
                        graph.Record(id, lintel.Element.UniqueId, deviation);
                    }
                }
            }
        }

        foreach(var opening in openings
                    .Where(o => o.Geometry?.Cut is null)) {
            var possible = FindPotentialLintels(opening, (lintels, index), search, margin);
            bool incomplete = unknownAnchor || opening.Geometry?.OpenTop is null;
            bool hasLocalizedConflict = opening.Geometry is {
                HasConflictingCut: true, SearchTopCenter: not null,
                Wall: not null
            };
            foreach(var lintel in possible) {
                incomplete = true;
                graph.MarkIncomplete(
                    lintel.Element.UniqueId,
                    "Manager.MatchLimitation.UnverifiedOpeningCandidate",
                    hasLocalizedConflict);
            }

            if(incomplete) {
                graph.MarkIncomplete(
                    opening.Element.UniqueId,
                    opening.Geometry?.LimitationKey
                    ?? "Manager.MatchLimitation.CutPlanesUnavailable",
                    opening.Geometry?.HasConflictingCut == true);
            }
        }

        return graph.Resolve(false);
    }

    /// <summary>Ищет совпавшие плоскости в раздельных строках с незавершённым поиском для проверки замка.</summary>
    internal static IEnumerable<OpeningLintelMatch> FindLockCandidates(
        IReadOnlyList<OpeningLintelMatch> rows,
        MatchLimits limits,
        double epsilon) {
        var lintels = rows
            .Where(row => row.Opening is null
                          && row.State == MatchState.Incomplete
                          && row.Lintel?.Geometry?.Anchor is not null)
            .Select(row => row.Lintel);
        var index = new MatchColumns<ManagerLintelSnapshot>(lintels, lintel => lintel.Geometry.Anchor.Center);
        double margin = RevitGeometry.ToInternalLength(limits.AlignmentMm) * Math.Sqrt(3) + epsilon;
        foreach(var row in rows
                    .Where(row => row.Lintel is null && row.State == MatchState.Incomplete)) {
            if(row.Opening.Geometry?.SearchPlanes is not { } target) {
                continue;
            }

            var bounds = new GeometryBounds(target.Center, target.Center);
            foreach(var lintel in index.Within(bounds, margin)) {
                var deviation = new PlaneDeviation(target, lintel.Geometry.Anchor, limits);
                if(deviation.InRange
                   && !deviation.IsShifted) {
                    var contact = new MatchContact(row.Opening.Element.UniqueId, lintel.Element.UniqueId, deviation);
                    yield return new OpeningLintelMatch(
                        row.Opening,
                        lintel,
                        MatchState.Confirmed,
                        [contact],
                        row.LimitationKey,
                        row.Conflict);
                }
            }
        }
    }

    // При неизвестном центре верха ограничивает поиск габаритами стены и известной нижней гранью проёма.
    private static IEnumerable<ManagerLintelSnapshot> FindPotentialLintels(
        ManagerOpeningSnapshot opening,
        (IReadOnlyList<ManagerLintelSnapshot> All, MatchColumns<ManagerLintelSnapshot> Index) lintels,
        Search search,
        double margin) {
        var geometry = opening.Geometry;
        if(geometry?.SearchPlanes is { } target) {
            var center = target.Center;
            return lintels.Index.Within(new GeometryBounds(center, center), margin)
                .Where(lintel => new PlaneDeviation(target, lintel.Geometry.Anchor, search.Limits).InRange);
        }

        var bounds = opening.CutWallUniqueId is { } host
            ? search.HostBounds(host)
            : null;
        var candidates = bounds is null
            ? lintels.All
            : lintels.Index.Within(bounds, margin)
                .Where(lintel => {
                    var location = lintel.Geometry.Anchor.Center;
                    return bounds.Overlaps(location, location, margin);
                });
        if(geometry?.LowestSillElevation is not { } sill) {
            return candidates;
        }

        double heightTolerance = RevitGeometry.ToInternalLength(
            search.Limits.SearchMm + PluginConfig.SystemPluginConfig.MatchRoundoffMm);
        return candidates
            .Where(lintel => lintel.Geometry?.Anchor is not { } anchor
                             || anchor.Center.Z + heightTolerance >= sill);
    }

    internal sealed class Search(MatchLimits limits, double epsilon, Func<string, GeometryBounds> hostBounds) {
        public MatchLimits Limits { get; } = limits;
        public double Epsilon { get; } = epsilon;
        public Func<string, GeometryBounds> HostBounds { get; } = hostBounds;
    }
}

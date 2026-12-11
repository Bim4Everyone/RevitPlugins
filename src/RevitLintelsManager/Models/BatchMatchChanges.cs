using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Services.Geometry;

namespace RevitLintelsManager.Models;

/// <summary>Учитывает только сохранённые изменения привязок между строками одного пакета.</summary>
internal sealed class BatchMatchChanges {
    private readonly HashSet<string> _affectedOpenings = [];
    private readonly Dictionary<string, ManagerLintelSnapshot> _changes = [];
    private HashSet<(string Opening, string Lintel, MatchState State)> _currentPairs;

    /// <summary>Отмечает проёмы, для которых старая или новая привязка могла изменить выбор пары.</summary>
    internal void Record(
        ProcessingReadData data,
        ManagerLintelSnapshot previous,
        ManagerLintelSnapshot current,
        MatchLimits limits) {
        if(previous is not null) {
            _changes[previous.Element.UniqueId] = null;
        }

        if(current is not null) {
            _changes[current.Element.UniqueId] = current;
        }

        _currentPairs = null;
        foreach(var anchor in new[] { previous?.Geometry?.Anchor, current?.Geometry?.Anchor }
                    .Where(a => a is not null)) {
            double margin = RevitGeometry.ToInternalLength(limits.SearchMm) * Math.Sqrt(3)
                            + RevitGeometry._lengthEpsilon;
            foreach(var opening in data.OpeningCenters.Within(
                        new GeometryBounds(anchor.Center, anchor.Center),
                        margin)) {
                if(new PlaneDeviation(opening.Geometry.Cut.TargetPlanes, anchor, limits).InRange) {
                    _affectedOpenings.Add(opening.Element.UniqueId);
                }
            }
        }
    }

    /// <summary>При пересечении зон поиска проверяет взаимность по числовым снимкам, включая соседей вне диапазона.</summary>
    internal bool PreservesPair(ProcessingReadData data, OpeningLintelMatch match, MatchLimits limits) {
        if(!_affectedOpenings.Contains(match.Opening?.Element.UniqueId)
           && !match.Contacts
               .Any(contact => _affectedOpenings.Contains(contact.OpeningId))) {
            return true;
        }

        if(_currentPairs is not null) {
            return _currentPairs.Contains(
                (match.Opening?.Element.UniqueId, match.Lintel?.Element.UniqueId, match.State));
        }

        var lintels = data.MatchLintels
            .Where(lintel => !_changes.ContainsKey(lintel.Element.UniqueId))
            .Concat(
                _changes.Values
                    .Where(lintel => lintel is not null))
            .ToList();
        var search = new OpeningLintelMatcher.Search(
            limits,
            RevitGeometry._lengthEpsilon,
            id => data.MatchHostBounds.TryGetValue(id, out var bounds) ? bounds : null);
        _currentPairs = OpeningLintelMatcher.Match((data.MatchOpenings, lintels), search, false)
            .Select(row => (row.Opening?.Element.UniqueId, row.Lintel?.Element.UniqueId, row.State))
            .ToHashSet();
        return _currentPairs.Contains((match.Opening?.Element.UniqueId, match.Lintel?.Element.UniqueId, match.State));
    }
}

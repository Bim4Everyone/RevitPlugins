using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Services.Revit;

namespace RevitLintelsManager.Services.Project;

// Обратный индекс позволяет выбирать аннотации владельца без обхода остальных связей документа.
internal sealed class AnnotationCatalog {
    private readonly Dictionary<long, AnnotationLinks> _byId = [];
    private readonly Dictionary<long, HashSet<long>> _byOwner = [];
    private readonly HashSet<long> _unknownLocks = [];

    /// <summary>Индексирует исходные марки и зависимости по владельцам.</summary>
    internal AnnotationCatalog(IEnumerable<AnnotationLinks> annotations) {
        foreach(var item in annotations) {
            Replace(item.Id, item);
        }
    }

    /// <summary>Собирает зависимости выбранных владельцев и ограничения с неизвестными ссылками.</summary>
    internal LintelAnnotationIndex ForOwners(ISet<long> owners) {
        return LintelAnnotationIndex.ForOwners(
            GetRelatedIds(owners)
                .OrderBy(id => id)
                .Select(id => _byId[id]),
            owners);
    }

    /// <summary>Возвращает владельцев связи до изменения или удаления аннотации.</summary>
    internal AnnotationLinks GetLinks(long id) {
        return _byId.TryGetValue(id, out var links)
            ? links
            : null;
    }

    /// <summary>Находит кандидатов на повторное чтение при изменении владельцев.</summary>
    internal HashSet<long> GetRelatedIds(IEnumerable<long> owners) {
        var ids = new HashSet<long>(_unknownLocks);
        foreach(long owner in owners) {
            if(_byOwner.TryGetValue(owner, out var related)) {
                ids.UnionWith(related);
            }
        }

        return ids;
    }

    /// <summary>Обновляет прямой и обратные индексы одной аннотации после изменения или удаления.</summary>
    internal void Replace(long id, AnnotationLinks current) {
        if(_byId.TryGetValue(id, out var previous)) {
            _byId.Remove(id);
            _unknownLocks.Remove(id);
            foreach(long owner in previous.Owners) {
                var related = _byOwner[owner];
                related.Remove(id);
                if(related.Count == 0) {
                    _byOwner.Remove(owner);
                }
            }
        }

        if(current is null) {
            return;
        }

        _byId.Add(id, current);
        if(current.UnknownLock) {
            _unknownLocks.Add(id);
        }

        foreach(long owner in current.Owners) {
            if(!_byOwner.TryGetValue(owner, out var related)) {
                _byOwner.Add(owner, related = []);
            }

            related.Add(id);
        }
    }
}

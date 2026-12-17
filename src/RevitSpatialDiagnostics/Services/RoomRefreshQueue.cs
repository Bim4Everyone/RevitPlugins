using System.Collections.Generic;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

using dosymep.Revit;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services;

/// <summary>Объединяет правки, сохраняя непроверенные помещения между вызовами Idling.</summary>
internal sealed class RoomRefreshQueue(RevitRepository repository) {
    private readonly RevitRepository _repository = repository;
    private readonly RoomChangeIndex _index = new();
    private readonly LinkedList<string> _order = new();
    private readonly Dictionary<string, LinkedListNode<string>> _pending = [];
    private readonly HashSet<string> _direct = [];
    private readonly HashSet<string> _checked = [];

    public string? First => _order.First?.Value;

    /// <summary>Выбирает прежних владельцев до получения новых границ и добавляет помещения в месте правки.</summary>
    public void Schedule(IReadOnlyCollection<ElementId> changes, IEnumerable<string> known) {
        if(changes.Count == 0) {
            return;
        }

        _checked.Clear();
        var affected = new HashSet<string>();
        foreach(var id in changes) {
            var element = _repository.Document.GetElement(id);
            if(element is AreaVolumeSettings or RevitLinkType) {
                ScheduleAll(known);
                return;
            }

            // При удалении GetElement возвращает null, а связь с прежними помещениями ещё доступна.
            _index.Collect(id.GetIdValue(), affected);
            if(element is Room room) {
                affected.Add(room.UniqueId);
            } else if(element != null && RevitRepository.CanBoundRoom(element)) {
                CollectCurrent(element, affected);
            }
        }

        _direct.UnionWith(affected);
        Enqueue(affected);
    }

    /// <summary>Определяет, нужно ли обслужить текущую строку до остальных.</summary>
    public bool Contains(string key) {
        return _pending.ContainsKey(key);
    }

    /// <summary>После успешного чтения обновляет связи и учитывает соседей без цепного обхода здания.</summary>
    public void Record(RoomFootprint footprint, SpatialItem? previous, SpatialItem next) {
        Complete(footprint.Key);
        if(_direct.Remove(footprint.Key)) {
            CollectNeighbors(previous?.Boundary ?? [], next.Boundary);
        }

        if(next.Boundary.Count == 0) {
            _index.KeepSearchArea(footprint);
        }

        _index.Set(footprint);
    }

    /// <summary>Удаляет старую запись даже при отмене размещения или замене помещения с тем же номером.</summary>
    public void Forget(string key, SpatialItem? previous) {
        Complete(key);
        _direct.Remove(key);
        if(previous != null) {
            CollectNeighbors(previous.Boundary, []);
        }

        _index.Remove(key);
    }

    // Глобальные настройки расчёта или загрузка связанной модели затрагивают произвольный набор уровней.
    private void ScheduleAll(IEnumerable<string> known) {
        _direct.Clear();
        var keys = _repository
            .GetRooms()
            .Select(room => room.UniqueId)
            .Concat(known);
        Enqueue(keys);
    }

    // Старое положение учитывается через индекс источников, новое — по габаритам и высоте.
    private void CollectCurrent(Element element, HashSet<string> affected) {
        long level = RevitRepository.GetSeparationLevel(element);
        if(RevitRepository.GetBounds(element) is RoomBounds box) {
            _index.Collect(box, level, affected);
        }
    }

    // Только непосредственные участники правки добавляют соседей по изменённым участкам общей границы.
    private void CollectNeighbors(IReadOnlyList<BoundaryPart> before, IReadOnlyList<BoundaryPart> after) {
        var affected = new HashSet<string>();
        foreach(string source in RoomResults.ChangedSources(before, after)) {
            _index.CollectBoundary(source, affected);
        }

        Enqueue(affected);
    }

    // Новая правка дополняет хвост текущей очереди. Один ключ не может занять два места.
    private void Enqueue(IEnumerable<string> keys) {
        foreach(string key in keys) {
            if(!_checked.Contains(key) && !_pending.ContainsKey(key)) {
                _pending.Add(key, _order.AddLast(key));
            }
        }
    }

    // Удаляет запись за константное время, в том числе при внеочередном выборе помещения.
    private void Complete(string key) {
        if(_pending.Count > 0) {
            _checked.Add(key);
        }

        if(_pending.TryGetValue(key, out var node)) {
            _order.Remove(node);
            _pending.Remove(key);
        }
    }
}

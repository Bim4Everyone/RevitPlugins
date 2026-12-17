using System;
using System.Collections.Generic;
using System.Windows;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services;

/// <summary>Поиск по прежним источникам границ и по положению новых элементов.</summary>
internal sealed class RoomChangeIndex {
    // Размер ячейки в футах влияет только на предварительный отбор, затем сверяются точные габариты.
    private const double CellSize = 32;
    private const int MaxCells = 256;
    private readonly Dictionary<string, RoomFootprint> _rooms = [];
    private readonly Dictionary<long, HashSet<string>> _dependencies = [];
    private readonly Dictionary<string, HashSet<string>> _boundaries = [];
    private readonly Dictionary<(int X, int Y), HashSet<string>> _cells = [];
    private readonly HashSet<string> _large = [];

    /// <summary>Заменяет все старые связи помещения, включая утраченные стены и прежний уровень.</summary>
    public void Set(RoomFootprint room) {
        Remove(room.Key);
        _rooms.Add(room.Key, room);
        foreach(long id in GetDependencies(room)) {
            Add(_dependencies, id, room.Key);
        }

        foreach(string source in room.Boundaries) {
            Add(_boundaries, source, room.Key);
        }

        if(room.Bounds is not RoomBounds box) {
            return;
        }

        var cells = Cells(box.Area);
        if(cells == null) {
            _large.Add(room.Key);
            return;
        }

        foreach(var cell in cells) {
            Add(_cells, cell, room.Key);
        }
    }

    /// <summary>При потере контура оставляет ориентиры для отмены удаления или постройки новой стены.</summary>
    public void KeepSearchArea(RoomFootprint room) {
        if(!_rooms.TryGetValue(room.Key, out var previous) || previous.Level != room.Level
           || previous.Phase != room.Phase || previous.Bounds is not RoomBounds box) {
            return;
        }

        if(room.Bounds is RoomBounds current && !box.Area.IntersectsWith(current.Area)) {
            return;
        }

        // Это только область поиска. Старая геометрия и результаты в окно не возвращаются.
        room.Bounds = box;
        room.Sources.UnionWith(previous.Sources);
    }

    /// <summary>Очищает связи удалённого помещения до возможной отмены удаления.</summary>
    public void Remove(string key) {
        if(!_rooms.TryGetValue(key, out var room)) {
            return;
        }

        _rooms.Remove(key);
        foreach(long id in GetDependencies(room)) {
            Remove(_dependencies, id, key);
        }

        foreach(string source in room.Boundaries) {
            Remove(_boundaries, source, key);
        }

        if(room.Bounds is RoomBounds box && !_large.Remove(key)) {
            foreach(var cell in Cells(box.Area) ?? []) {
                Remove(_cells, cell, key);
            }
        }
    }

    /// <summary>Выбирает помещения по ID до правки, даже если исходный элемент уже удалён.</summary>
    public void Collect(long id, HashSet<string> result) {
        if(_dependencies.TryGetValue(id, out var keys)) {
            result.UnionWith(keys);
        }
    }

    /// <summary>Для связанной модели учитывает одновременно экземпляр связи и элемент внутри неё.</summary>
    public void CollectBoundary(string source, HashSet<string> result) {
        if(_boundaries.TryGetValue(source, out var keys)) {
            result.UnionWith(keys);
        }
    }

    /// <summary>Выбирает помещения под новым положением стены, колонны или разделителя.</summary>
    public void Collect(RoomBounds bounds, long separationLevel, HashSet<string> result) {
        var cells = Cells(bounds.Area);
        if(cells == null) {
            Intersect(_rooms.Keys, bounds, separationLevel, result);
            return;
        }

        var candidates = new HashSet<string>(_large);
        foreach(var cell in cells) {
            if(_cells.TryGetValue(cell, out var keys)) {
                candidates.UnionWith(keys);
            }
        }

        Intersect(candidates, bounds, separationLevel, result);
    }

    // Габариты проверяются в памяти, без повторного получения петель из модели.
    private void Intersect(IEnumerable<string> keys, RoomBounds bounds, long level, HashSet<string> result) {
        foreach(string key in keys) {
            var room = _rooms[key];
            if(level > 0 && room.Level != level) {
                continue;
            }

            if(room.Bounds is RoomBounds box && box.Intersects(bounds, level > 0)) {
                result.Add(key);
            }
        }
    }

    // В пределах документа ID экземпляров, типов, уровней и стадий принадлежат одному пространству.
    private static IEnumerable<long> GetDependencies(RoomFootprint room) {
        return room.Sources
            .Concat(room.Types)
            .Append(room.Id)
            .Append(room.Level)
            .Append(room.Phase)
            .Where(id => id > 0);
    }

    // Чрезмерно большие объекты проверяются отдельно, без выделения сетки на весь проект.
    private static List<(int X, int Y)>? Cells(Rect area) {
        if(area.IsEmpty) {
            return [];
        }

        int left = (int) Math.Floor(area.Left / CellSize);
        int right = (int) Math.Floor(area.Right / CellSize);
        int top = (int) Math.Floor(area.Top / CellSize);
        int bottom = (int) Math.Floor(area.Bottom / CellSize);
        if((right - left + 1L) * (bottom - top + 1L) > MaxCells) {
            return null;
        }

        var cells = new List<(int X, int Y)>();
        for(int x = left; x <= right; x++) {
            for(int y = top; y <= bottom; y++) {
                cells.Add((x, y));
            }
        }

        return cells;
    }

    // Связывает ключ с одной строкой один раз, даже если стена образует несколько сегментов.
    private static void Add<T>(Dictionary<T, HashSet<string>> map, T id, string key) where T : notnull {
        if(!map.TryGetValue(id, out var keys)) {
            keys = [];
            map.Add(id, keys);
        }

        keys.Add(key);
    }

    // Пустые ячейки и связи больше не участвуют в поиске.
    private static void Remove<T>(Dictionary<T, HashSet<string>> map, T id, string key) where T : notnull {
        if(map.TryGetValue(id, out var keys) && keys.Remove(key) && keys.Count == 0) {
            map.Remove(id);
        }
    }
}

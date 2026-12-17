using System.Collections.Generic;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Зависимости помещения на момент чтения без ссылок на элементы Revit.</summary>
internal sealed class RoomFootprint(string key, long id, long level, long phase) {
    public string Key { get; } = key;
    public long Id { get; } = id;
    public long Level { get; } = level;
    public long Phase { get; } = phase;
    public RoomBounds? Bounds { get; set; }
    public HashSet<long> Sources { get; } = [];
    public HashSet<string> Boundaries { get; } = [];
    public HashSet<long> Types { get; } = [];
}

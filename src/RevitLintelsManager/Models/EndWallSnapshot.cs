namespace RevitLintelsManager.Models;

/// <summary>Границы стены для выбора соседей после изменения фактической ширины перемычки.</summary>
internal sealed class EndWallSnapshot(string uniqueId, GeometryBounds bounds, bool concrete) {

    public string UniqueId { get; } = uniqueId;
    public GeometryBounds Bounds { get; } = bounds;
    public bool Concrete { get; } = concrete;
}

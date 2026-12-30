namespace RevitSpatialDiagnostics.Models;

/// <summary>Положение помещения и результат проверки на одном плане, независимо от выбранной лупы.</summary>
internal sealed class RoomPlanResult(SpatialItem item, bool? inside, bool fits) {
    public SpatialItem Item { get; } = item;
    public bool? Inside { get; } = inside;
    public bool Fits { get; } = fits;
    public RoomVisibility? Visibility { get; set; }
}

namespace RevitSpatialDiagnostics.Models;

/// <summary>Состояние помещения на одном плане и объяснение результата без ссылок на объекты Revit.</summary>
internal sealed class RoomVisibility(VisibilityState state, string reason) {
    public VisibilityState State { get; } = state;
    public string Reason { get; } = reason;
}

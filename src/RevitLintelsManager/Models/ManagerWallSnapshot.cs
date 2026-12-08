namespace RevitLintelsManager.Models;

/// <summary>Ключи стены и толщина из свойств экземпляра.</summary>
internal sealed class ManagerWallSnapshot(string uniqueId, string typeUniqueId, double? widthMm) {

    public string UniqueId { get; } = uniqueId;
    public string TypeUniqueId { get; } = typeUniqueId;
    public double? WidthMm { get; } = widthMm;
}

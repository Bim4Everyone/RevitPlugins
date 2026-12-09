namespace RevitLintelsManager.Models;

/// <summary>Стадии элемента; пустая строка означает явно неназначенную стадию.</summary>
internal sealed class ManagerElementPhases(
    string createdName,
    string demolishedName,
    long? createdId = null,
    long? demolishedId = null) {
    public string CreatedName { get; } = createdName;
    public string DemolishedName { get; } = demolishedName;
    public long? CreatedId { get; } = createdId;
    public long? DemolishedId { get; } = demolishedId;

    /// <summary>Сравнивает идентичность и отображаемые имена стадий.</summary>
    public bool HasSameValues(ManagerElementPhases other) {
        return other is not null
               && CreatedId == other.CreatedId
               && DemolishedId == other.DemolishedId
               && CreatedName == other.CreatedName
               && DemolishedName == other.DemolishedName;
    }
}

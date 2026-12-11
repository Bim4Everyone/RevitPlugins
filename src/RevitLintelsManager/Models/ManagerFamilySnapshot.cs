namespace RevitLintelsManager.Models;

/// <summary>Общие факты экземпляра семейства; числовой ID хранится в Information.</summary>
internal sealed class ManagerFamilySnapshot(
    string uniqueId,
    string familyUniqueId,
    string typeUniqueId,
    string typeName,
    ManagerElementInfo information) {
    public string UniqueId { get; } = uniqueId;
    public string FamilyUniqueId { get; } = familyUniqueId;
    public string TypeUniqueId { get; } = typeUniqueId;
    public string TypeName { get; } = typeName;
    public ManagerElementInfo Information { get; } = information;
}

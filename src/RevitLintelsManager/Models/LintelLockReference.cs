namespace RevitLintelsManager.Models;

/// <summary>Идентичность ссылки в пределах текущего чтения документа.</summary>
internal sealed class LintelLockReference(long? ownerId, string representation) {

    public long? OwnerId { get; } = ownerId;
    public string Representation { get; } = representation;
}

namespace RevitLintelsManager.Models.Configs;

/// <summary>Ключ элемента конфигурации в исходном документе.</summary>
internal sealed class ConfigElementKey(string uniqueId, string name) {

    public string UniqueId { get; } = uniqueId;
    public string Name { get; } = name;
}

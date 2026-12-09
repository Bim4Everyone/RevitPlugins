using RevitLintelsManager.Enum;
using RevitLintelsManager.Models.Settings;

namespace RevitLintelsManager.Models.Configs;

/// <summary>Хранит исходный ключ и результат разрешения без ссылок на объекты Revit.</summary>
internal sealed class StructureTypeSelection(
    StructureTypeSettings settings,
    StructureTypeResolution resolution,
    string uniqueId,
    string displayFamilyName) {
    /// <summary>Создаёт неизменяемый результат для одного сохранённого ключа.</summary>
    public StructureTypeSelection(
        StructureTypeSettings settings,
        StructureTypeResolution resolution,
        string uniqueId = null)
        : this(settings, resolution, uniqueId, settings?.FamilyName) {
    }

    public StructureTypeSettings Settings { get; } = settings;
    public StructureTypeResolution Resolution { get; } = resolution;
    public string UniqueId { get; } = uniqueId;
    public string DisplayFamilyName { get; } = displayFamilyName;
}

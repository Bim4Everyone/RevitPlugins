using RevitLintelsManager.Enum;
using RevitLintelsManager.Models.Settings;

namespace RevitLintelsManager.Models.Configs;

/// <summary>Хранит исходный ключ и результат разрешения без ссылок на объекты Revit.</summary>
internal sealed class StructureTypeSelection {
    /// <summary>Создаёт неизменяемый результат для одного сохранённого ключа.</summary>
    public StructureTypeSelection(StructureTypeSettings settings, StructureTypeResolution resolution,
        string uniqueId = null) : this(settings, resolution, uniqueId, settings?.FamilyName) {
    }

    /// <summary>Добавляет имя семейства из каталога Revit для поиска и отображения.</summary>
    internal StructureTypeSelection(StructureTypeSettings settings, StructureTypeResolution resolution,
        string uniqueId, string displayFamilyName) {
        Settings = settings;
        Resolution = resolution;
        UniqueId = uniqueId;
        DisplayFamilyName = displayFamilyName;
    }

    public StructureTypeSettings Settings { get; }
    public StructureTypeResolution Resolution { get; }
    public string UniqueId { get; }
    public string DisplayFamilyName { get; }
}

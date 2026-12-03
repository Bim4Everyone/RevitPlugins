using RevitLintelsManager.Models.Settings;

namespace RevitLintelsManager.Models.Configs;

/// <summary>Результат разрешения сохранённого выбора в исходном документе.</summary>
public enum StructureTypeResolution {
    Resolved,
    Ambiguous = 2,
    Invalid,
    UnsupportedCategory
}

/// <summary>Хранит исходный ключ и результат разрешения без ссылок на объекты Revit.</summary>
public sealed class StructureTypeSelection {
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
        _displayFamilyName = displayFamilyName;
    }

    public StructureTypeSettings Settings { get; }
    public StructureTypeResolution Resolution { get; }
    public string UniqueId { get; }
    internal string _displayFamilyName { get; }
}

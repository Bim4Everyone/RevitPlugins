namespace RevitLintelsManager.Enum;

/// <summary>Результат разрешения сохранённого выбора в исходном документе.</summary>
public enum StructureTypeResolution {
    Resolved,
    Ambiguous = 2,
    Invalid,
    UnsupportedCategory
}

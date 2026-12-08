namespace RevitLintelsManager.Enum;

/// <summary>Доступность настроенного параметра для отдельного экземпляра.</summary>
internal enum LintelParameterState {
    Writable,
    Missing,
    Ambiguous,
    Incompatible,
    Type,
    ReadOnly,
    Unavailable
}

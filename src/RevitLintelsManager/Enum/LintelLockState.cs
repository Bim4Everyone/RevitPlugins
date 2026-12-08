namespace RevitLintelsManager.Enum;

/// <summary>Степень подтверждения геометрического замка для конкретной пары.</summary>
internal enum LintelLockState {
    Confirmed,
    Absent,
    UnsuitableDependency,
    ReferencesUnavailable,
    Unreadable,
    Ambiguous,
    Stale
}

namespace RevitLintelsManager.Enum;

/// <summary>Поддерживаемый тип зависимости или техническое ограничение её чтения.</summary>
internal enum LintelLockDependencyKind {
    Direct,
    Other,
    Chain,
    Unsupported
}

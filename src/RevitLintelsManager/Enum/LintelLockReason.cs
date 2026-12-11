namespace RevitLintelsManager.Enum;

/// <summary>Причина результата чтения, которую может использовать последующий анализ.</summary>
internal enum LintelLockReason {
    None,
    SourceDocumentUnavailable,
    PairChanged,
    OpeningReferenceUnavailable,
    LintelReferenceUnavailable,
    MultipleCentralReferences,
    DependencyUnreadable,
    UnsupportedDependency,
    IndirectDependency
}

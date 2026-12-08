namespace RevitLintelsManager.Enum;

/// <summary>Независимые результаты сравнения с эталоном размещения.</summary>
internal enum LintelDifferenceCode {
    Family,
    Type,
    Width,
    Length,
    Flag,
    ParameterUnavailable,
    SideParametersUnavailable,
    Level,
    LevelUnavailable,
    CreatedPhase,
    CreatedPhaseUnavailable,
    DemolishedPhase,
    DemolishedPhaseUnavailable,
    Along,
    Across,
    Height,
    Orientation,
    GeometryUnavailable,
    LockMissing,
    LockUnavailable
}

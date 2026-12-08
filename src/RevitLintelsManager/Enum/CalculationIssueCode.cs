namespace RevitLintelsManager.Enum;

/// <summary>Причины, блокирующие применение расчёта.</summary>
internal enum CalculationIssueCode {
    WallTypeUnresolved,
    NoPlacementGroup,
    ConflictingPlacementGroups,
    NoWidthRule,
    ConflictingRules,
    InvalidConfiguration,
    InvalidDimensions,
    LintelTypeUnavailable,
    GeometryUnavailable,
    GeometryAmbiguous,
    InsufficientCentralMasonry,
    InsufficientSideMasonry,
    NoEligibleAttachment,
    FamilySemanticsUnavailable,
    ParameterUnavailable,
    InvalidPlacementContext,
    OpeningCutUnavailable
}

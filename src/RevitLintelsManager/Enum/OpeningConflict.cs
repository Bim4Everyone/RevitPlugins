namespace RevitLintelsManager.Enum;

/// <summary>Подтверждённая причина конфликта проёмов в несопоставленной строке.</summary>
internal enum OpeningConflict {
    None,
    IntersectingCuts,
    CompetingOpenings
}

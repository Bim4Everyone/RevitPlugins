namespace RevitLintelsManager.Enum;

/// <summary>Технический результат поиска, независимый от статусов и действий менеджера.</summary>
internal enum MatchState {
    Confirmed,
    Shifted,
    NoCandidate,
    OneWay,
    Ambiguous,
    Incomplete
}

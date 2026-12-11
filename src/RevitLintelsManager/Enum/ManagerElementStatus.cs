namespace RevitLintelsManager.Enum;

/// <summary>Основной статус элемента; причины представлены отдельными диагностиками.</summary>
internal enum ManagerElementStatus {
    Missing,
    Correct,
    Warning,
    Fixed,
    Grouped,
    NotAnalyzed,
    LintelNotRequired,
    MultipleOpenings,
    OpeningConflict
}

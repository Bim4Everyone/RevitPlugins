namespace RevitSpatialDiagnostics.Models;

/// <summary>Ограничивает работу с видами в зависимости от действия пользователя.</summary>
internal enum PlanCheckMode {
    Paused,
    Preload,
    ShowList,
    Browse,
    CheckAll
}

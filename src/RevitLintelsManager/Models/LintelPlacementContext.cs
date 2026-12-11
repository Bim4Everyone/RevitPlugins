namespace RevitLintelsManager.Models;

/// <summary>Размещение по идентификаторам исходного документа. Стадия сноса может быть не назначена.</summary>
internal sealed class LintelPlacementContext(
    string levelId,
    string createdPhaseId,
    long demolishedPhaseId,
    long activeWorksetId,
    LintelParameterValue fixation) {
    public string LevelId { get; } = levelId;
    public string CreatedPhaseId { get; } = createdPhaseId;
    public long DemolishedPhaseId { get; } = demolishedPhaseId;
    public long ActiveWorksetId { get; } = activeWorksetId;
    public LintelParameterValue Fixation { get; } = fixation;
}

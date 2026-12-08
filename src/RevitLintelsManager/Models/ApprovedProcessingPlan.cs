namespace RevitLintelsManager.Models;

/// <summary>Однократное исполнение каждого назначения подтверждённого плана в API-контексте.</summary>
internal sealed class ApprovedProcessingPlan(ProcessingPlan plan) {
    public BatchMatchChanges MatchChanges { get; } = new();
    public ProcessingPlan Plan { get; } = plan;
    public long Generation { get; internal set; } = plan.Generation;
    public bool IsStopped { get; internal set; }
}

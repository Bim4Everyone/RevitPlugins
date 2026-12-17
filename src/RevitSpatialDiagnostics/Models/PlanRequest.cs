namespace RevitSpatialDiagnostics.Models;

/// <summary>Без конкретной находки показывается весь контур, без вида выполняется подбор планов.</summary>
internal sealed class PlanRequest(ContourIssue? issue, PlanChoice? choice) {
    public ContourIssue? Issue { get; } = issue;
    public PlanChoice? Choice { get; } = choice;
}

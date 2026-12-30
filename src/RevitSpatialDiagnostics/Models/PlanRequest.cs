namespace RevitSpatialDiagnostics.Models;

/// <summary>Без конкретной находки показывается весь контур, без вида выполняется подбор планов.</summary>
internal sealed class PlanRequest(ContourIssue? issue, PlanChoice? choice, PlanAction action) {
    public ContourIssue? Issue { get; } = issue;
    public PlanChoice? Choice { get; } = choice;
    public PlanAction Action { get; } = action;
    public string? SuggestedId { get; set; }

    /// <summary>Сверяет команду с повторной проверкой конкретного плана перед переходом.</summary>
    public bool CanExecute(PlanChoice plan) {
        if(plan.IsLoading) {
            return false;
        }

        bool visible = plan.IsSamePhase && plan.Visibility == VisibilityState.Visible;
        bool inside = Issue == null ? plan.CanShowContour : plan.CanShowIssue;
        return Action switch {
            PlanAction.Select => visible,
            PlanAction.Zoom => visible && inside,
            PlanAction.Locate => plan.IsSamePhase && inside,
            PlanAction.Open => true,
            _ => false
        };
    }
}

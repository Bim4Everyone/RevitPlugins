namespace RevitSpatialDiagnostics.Models;

/// <summary>Снимок плана. Выбор помещения и попадание геометрии в обрезку независимы.</summary>
internal sealed class PlanChoice(string uniqueId, string name) {
    public string UniqueId { get; } = uniqueId;
    public string Name { get; } = name;
    public bool IsCurrent { get; set; }
    public bool IsOpen { get; set; }
    public bool IsLoading { get; set; }
    public bool IsPrechecked { get; set; }
    public bool IsSamePhase { get; set; }
    public VisibilityState Visibility { get; set; }
    public string Reason { get; set; } = string.Empty;
    public bool CropKnown { get; set; }
    public bool HasContour { get; set; }
    public bool CanShowContour { get; set; }
    public bool CanShowIssue { get; set; }

    /// <summary>Возвращает план только при однозначном выборе среди уже открытых вкладок.</summary>
    public static PlanChoice? Suggest(IEnumerable<PlanChoice> plans) {
        PlanChoice? candidate = null;
        bool ambiguous = false;
        foreach(var plan in plans) {
            if(plan.IsLoading && plan.IsOpen) {
                ambiguous = true;
            }

            if(!plan.IsSamePhase || plan.Visibility != VisibilityState.Visible || plan.IsLoading) {
                continue;
            }

            if(plan.IsCurrent) {
                return plan;
            }

            if(plan.IsOpen) {
                ambiguous |= candidate != null;
                candidate = plan;
            }
        }

        return ambiguous ? null : candidate;
    }
}

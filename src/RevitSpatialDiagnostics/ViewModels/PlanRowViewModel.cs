using dosymep.SimpleServices;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.ViewModels;

/// <summary>Оценивает пригодность плана для конкретной цели отдельно от видимости помещения.</summary>
internal sealed class PlanRowViewModel {
    /// <summary>Преобразует результат проверки в строку и явно определяет действие кнопки.</summary>
    public PlanRowViewModel(PlanChoice plan, ContourIssue? issue, bool manual, ILocalizationService localization) {
        Plan = plan;
        WasLoading = plan.IsLoading;
        var target = CreateTarget(plan, issue, manual);
        IsSuitable = target.CanExecute(plan);
        Request = GetAction(target, plan, IsSuitable);
        IsCandidate = plan.IsLoading && (!plan.IsPrechecked || plan.IsSamePhase && (manual || FitsTarget));
        Target = localization.GetLocalizedString(GetTargetKey(plan, issue));
        Reason = GetReason(plan, issue, localization);
    }

    public PlanChoice Plan { get; }
    public bool WasLoading { get; }
    public bool IsSuitable { get; }
    public bool IsCandidate { get; }
    public bool IsLimited => (Plan.IsPrechecked || !Plan.IsLoading)
        && (!Plan.IsSamePhase || !Plan.CropKnown || !FitsTarget);
    public bool FitsTarget => Request.Issue == null ? Plan.CanShowContour : Plan.CanShowIssue;
    public PlanRequest Request { get; }
    public string Target { get; }
    public string Reason { get; }

    // При ручном выборе пользователь открывает план в его исходном масштабе.
    private static PlanRequest CreateTarget(PlanChoice plan, ContourIssue? issue, bool manual) {
        var action = manual ? PlanAction.Select : PlanAction.Zoom;
        return new PlanRequest(issue, plan, action);
    }

    // При скрытом помещении можно приблизить только координаты, при обрезке — лишь открыть план.
    private static PlanRequest GetAction(PlanRequest target, PlanChoice plan, bool suitable) {
        if(suitable || target.Action == PlanAction.Select || plan.IsLoading) {
            return target;
        }

        var locate = new PlanRequest(target.Issue, plan, PlanAction.Locate);
        if(locate.CanExecute(plan)) {
            return locate;
        }

        return new PlanRequest(target.Issue, plan, PlanAction.Open);
    }

    // Выводит статус именно той геометрии, для которой пользователь открыл окно.
    private static string GetTargetKey(PlanChoice plan, ContourIssue? issue) {
        if(plan.IsLoading && !plan.IsPrechecked) {
            return "PlanPicker.Unchecked";
        }

        if(!plan.IsSamePhase) {
            return "PlanPicker.OtherPhase";
        }

        if(issue == null && !plan.HasContour) {
            return "PlanPicker.NoBoundary";
        }

        if(!plan.CropKnown) {
            return "PlanPicker.CropUnknown";
        }

        if(issue != null) {
            return plan.CanShowIssue ? "PlanPicker.InCrop" : "PlanPicker.Outside";
        }

        return plan.CanShowContour ? "PlanPicker.InCrop" : "PlanPicker.Cropped";
    }

    // Сохраняет все причины видимости и добавляет результат независимой проверки обрезки.
    private static string GetReason(PlanChoice plan, ContourIssue? issue, ILocalizationService localization) {
        if(plan.IsLoading) {
            return localization.GetLocalizedString("PlanPicker.UncheckedHint");
        }

        if(!plan.IsSamePhase || !plan.HasContour || !plan.CropKnown) {
            return plan.Reason;
        }

        string key = plan.CanShowContour ? "PlanPicker.FitsAll" : "PlanPicker.CroppedAll";
        if(issue != null) {
            key = plan.CanShowIssue ? "PlanPicker.FitsIssue" : "PlanPicker.CroppedIssue";
        }

        return $"{plan.Reason} {localization.GetLocalizedString(key)}";
    }
}

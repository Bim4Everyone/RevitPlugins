using System.Windows.Input;

using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.ViewModels;

/// <summary>Раздел контура активного объекта с общим и точечным просмотром.</summary>
internal class ContourViewModel : BaseViewModel {
    private ContourIssue? _selectedIssue;
    private string _planName = string.Empty;
    private string? _planId;

    /// <summary>Создаёт команды перехода и выбора плана для текущего объекта.</summary>
    public ContourViewModel(SpatialItem item) {
        Item = item;
        _selectedIssue = item.Issues?.FirstOrDefault();
        PreviewCommand = RelayCommand.Create<ContourIssue?>(RequestZoom, CanPreview);
        PickPlanCommand = RelayCommand.Create(PickPlan);
    }

    public SpatialItem Item { get; }
    public ICommand PreviewCommand { get; }
    public ICommand PickPlanCommand { get; }
    public PlanRequest? Pending { get; private set; }

    public ContourIssue? SelectedIssue {
        get => _selectedIssue;
        set => RaiseAndSetIfChanged(ref _selectedIssue, value);
    }

    public bool HasPlan => PlanName.Length > 0;

    public string PlanName {
        get => _planName;
        private set {
            if(_planName != value) {
                RaiseAndSetIfChanged(ref _planName, value);
                RaisePropertyChanged(nameof(HasPlan));
            }
        }
    }

    /// <summary>Запоминает идентификатор именно того плана, имя которого видит пользователь.</summary>
    public void SetPlan(PlanChoice? plan) {
        _planId = plan?.UniqueId;
        PlanName = plan?.Name ?? string.Empty;
    }

    /// <summary>Забирает последний запрос один раз в контексте Revit.</summary>
    public PlanRequest? TakeRequest() {
        var request = Pending;
        Pending = null;
        return request;
    }

    // У помещения без дефектов остаётся доступен обзор существующей границы.
    private bool CanPreview(ContourIssue? issue) {
        return issue == null ? Item.Boundary.Count > 0 : issue.Finding != null;
    }

    // Обработчики WPF передают только данные. Последнее нажатие заменяет предыдущее.
    private void RequestZoom(ContourIssue? issue) {
        if(issue != null) {
            SelectedIssue = issue;
        }

        Pending = new PlanRequest(issue, null, PlanAction.Zoom) { SuggestedId = _planId };
    }

    // Проверка планов доступна независимо от количества проблем и наличия контура.
    private void PickPlan() {
        Pending = new PlanRequest(null, null, PlanAction.Select);
    }
}

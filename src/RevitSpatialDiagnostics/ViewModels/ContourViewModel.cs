using System.Collections.Generic;
using System.Windows.Input;

using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.ViewModels;

/// <summary>Раздел контура активного объекта с общим и точечным просмотром.</summary>
internal class ContourViewModel : BaseViewModel {
    private ContourIssue? _selectedIssue;
    private bool _isExpanded = true;
    private bool _isPreviewOpen;
    private IReadOnlyList<PlanChoice> _plans = [];
    private ContourIssue? _target;

    /// <summary>Создаёт команды перехода и выбора плана для текущего объекта.</summary>
    public ContourViewModel(SpatialItem item) {
        Item = item;
        _selectedIssue = item.Issues?.FirstOrDefault();
        PreviewCommand = RelayCommand.Create<ContourIssue?>(RequestZoom, CanPreview);
        ChoosePlanCommand = RelayCommand.Create<PlanChoice>(ChoosePlan);
    }

    public SpatialItem Item { get; }
    public ICommand PreviewCommand { get; }
    public ICommand ChoosePlanCommand { get; }
    public PlanRequest? Pending { get; private set; }

    public ContourIssue? SelectedIssue {
        get => _selectedIssue;
        set => RaiseAndSetIfChanged(ref _selectedIssue, value);
    }

    public bool IsExpanded {
        get => _isExpanded;
        set => RaiseAndSetIfChanged(ref _isExpanded, value);
    }

    public bool IsPreviewOpen {
        get => _isPreviewOpen;
        set => RaiseAndSetIfChanged(ref _isPreviewOpen, value);
    }

    public IReadOnlyList<PlanChoice> Plans {
        get => _plans;
        private set => RaiseAndSetIfChanged(ref _plans, value);
    }

    /// <summary>Открывает выбор только при наличии нескольких подходящих планов.</summary>
    public void ShowPlans(IReadOnlyList<PlanChoice> plans) {
        Plans = plans;
        IsPreviewOpen = true;
    }

    /// <summary>Забирает последний запрос один раз в контексте Revit.</summary>
    public PlanRequest? TakeRequest() {
        var request = Pending;
        Pending = null;
        return request;
    }

    // Доступны только найденные дефекты и их общий обзор.
    private bool CanPreview(ContourIssue? issue) {
        return Item.IssueCount > 0;
    }

    // Обработчики WPF передают только данные. Последнее нажатие заменяет предыдущее.
    private void RequestZoom(ContourIssue? issue) {
        IsPreviewOpen = false;
        if(issue != null) {
            SelectedIssue = issue;
        }

        _target = issue;
        Pending = new PlanRequest(issue, null);
    }

    // Выбор в списке сохраняет исходную цель приближения.
    private void ChoosePlan(PlanChoice choice) {
        IsPreviewOpen = false;
        Pending = new PlanRequest(_target, choice);
    }
}

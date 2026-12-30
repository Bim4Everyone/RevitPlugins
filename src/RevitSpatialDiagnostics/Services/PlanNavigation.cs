using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

using dosymep.Revit;
using dosymep.SimpleServices;

using RevitSpatialDiagnostics.Models;
using RevitSpatialDiagnostics.ViewModels;

namespace RevitSpatialDiagnostics.Services;

/// <summary>Связывает обе лупы и выбор плана с текущим помещением в контексте Idling.</summary>
internal sealed class PlanNavigation(
    RevitRepository repository,
    PlanCatalog catalog,
    ILocalizationService localization) {
    private readonly RevitRepository _repository = repository;
    private readonly PlanCatalog _catalog = catalog;
    private readonly ILocalizationService _localization = localization;
    private ContourViewModel? _section;
    private PlanRequest? _opening;
    private PlanRequest? _afterZoom;
    private ContourIssue? _finding;
    private string? _result;
    private ElementId? _resultView;
    private bool _refreshPicker;
    private readonly Stopwatch _activation = new();
    private ElementId? _sourceView;
    private bool? _activated;
    private int? _pausedAt;

    public PlanPickerViewModel? Picker { get; private set; }
    public bool HasPending => _opening != null || _pausedAt == null && _catalog.HasPending;
    public PlanCrop? ActiveCrop => _catalog.ActiveCrop;
    public string Status { get; private set; } = string.Empty;

    /// <summary>Отменяет переходы, когда выбранное помещение или исходный документ недоступны.</summary>
    public void Reset() {
        if(_section != null) {
            _section.SetPlan(null);
        }

        _section = null;
        _result = null;
        Status = string.Empty;
        ClosePicker();
        _catalog.Reset();
    }

    /// <summary>Смена вкладки влияет на подпись кнопки, но не удаляет результаты проверки этажа.</summary>
    public void ViewChanging() {
        _result = null;
    }

    /// <summary>Запоминает ответ Revit. Работа с окном плана откладывается до следующего Idling.</summary>
    public void ViewChanged(bool success) {
        if(_opening != null) {
            _activated = success;
        }
    }

    /// <summary>Учитывает правки документа перед обработкой запроса, включая отмену и повтор.</summary>
    public void ModelChanged(IReadOnlyCollection<ElementId> changes) {
        _result = null;
        _catalog.ModelChanged(changes);
    }

    /// <summary>Забирает подтверждение только для сохранённого помещения и открытого окна.</summary>
    public PlanRequest? TakeRequest(ContourViewModel? section) {
        if(Picker == null) {
            return section?.TakeRequest();
        }

        if(Picker.IsCancelled || section != _section) {
            ClosePicker();
            return null;
        }

        return Picker.TakeRequest();
    }

    /// <summary>Обновляет подпись плана и обрабатывает один явный запрос пользователя.</summary>
    public void Synchronize(Room room, ContourViewModel section, PlanRequest? request) {
        if(_section != section) {
            Reset();
            _section = section;
        }

        if(request != null) {
            _result = null;
            _opening = null;
            _afterZoom = null;
            _pausedAt = null;
            Start(room, section, request);
        } else if(_opening != null) {
            FinishActivation(room, section);
        }

        if(_opening != null) {
            Status = _localization.GetLocalizedString("PlanNav.Opening", _opening.Choice!.Name);
            return;
        }

        if(_pausedAt != Picker?.InteractionVersion) {
            _pausedAt = null;
        }

        bool changed = Refresh(room, section);
        if(Picker != null && changed && _afterZoom == null) {
            Picker.Update(_catalog.Plans.ToArray(), _catalog.IsIncomplete);
        }

        UpdateButton(section);
    }

    /// <summary>При сбое сохраняет цель, фильтры и выбранный план для повторной попытки.</summary>
    public void AfterDisplay(bool failed) {
        if(_afterZoom == null || _section == null) {
            return;
        }

        var request = _afterZoom;
        _afterZoom = null;
        if(failed && request.Action == PlanAction.Zoom) {
            Fail(request, "PlanNav.GraphicsError");
            return;
        }

        ClosePicker();
    }

    // Перестраивает список по изменению выбора или вкладок, а затем проверяет следующую порцию планов.
    private bool Refresh(Room room, ContourViewModel section) {
        bool showList = Picker != null && _afterZoom == null;
        var issue = showList ? _finding : section.SelectedIssue;
        _catalog.Prioritize(Picker?.PriorityPlan, Picker?.VisiblePlanIds ?? []);
        bool changed = _catalog.Update(room, section.Item, issue, GetMode());
        bool refresh = changed || _refreshPicker;
        _refreshPicker = false;
        return refresh;
    }

    // Первый показ списка не должен ждать построения графики произвольного неоткрытого вида.
    private PlanCheckMode GetMode() {
        if(_pausedAt != null || _afterZoom != null) {
            return PlanCheckMode.Paused;
        }

        if(Picker == null || Picker.IsStopped) {
            return PlanCheckMode.Preload;
        }

        if(Picker.IsScanning) {
            return PlanCheckMode.CheckAll;
        }

        return _refreshPicker ? PlanCheckMode.ShowList : PlanCheckMode.Browse;
    }

    // Автоподстановка не меняет ни активную вкладку, ни её текущий масштаб.
    private void UpdateButton(ContourViewModel section) {
        var plan = _catalog.Suggested;
        section.SetPlan(plan);
        if(_resultView != _repository.ActiveUiDocument.ActiveView?.Id) {
            _result = null;
        }

        string key = _result ?? StatusKey(plan);
        Status = _localization.GetLocalizedString(key);
    }

    // Отделяет статус видимости помещения от применимости плана к общей и точечной лупам.
    private string StatusKey(PlanChoice? plan) {
        if(plan == null) {
            return _catalog.HasPending ? "PlanNav.Checking" : "MainWindow.PickPlan";
        }

        if(!plan.IsCurrent) {
            return "PlanNav.Background";
        }

        if(!plan.CropKnown) {
            return "PlanNav.Crop";
        }

        if(_section?.SelectedIssue != null && !plan.CanShowIssue && _finding == null) {
            return "PlanNav.Outside";
        }

        return plan.HasContour && !plan.CanShowContour ? "PlanNav.Partial" : "PlanNav.Active";
    }

    // По нажатию на имя всегда открывается диалог, по лупе сначала проверяется подставленный план.
    private void Start(Room room, ContourViewModel section, PlanRequest request) {
        if(request.Choice == null) {
            // Сверяем вкладки, которые пользователь мог поменять между щелчком и Idling.
            _catalog.Update(room, section.Item, section.SelectedIssue, PlanCheckMode.Paused);
        }

        var choice = request.Choice ?? _catalog.Suggested;
        if(request.Choice == null && request.Action == PlanAction.Select) {
            ShowPicker(new PlanRequest(null, choice, PlanAction.Select), null);
            return;
        }

        if(request.Choice == null && (choice == null || request.SuggestedId != choice.UniqueId)) {
            string? notice = request.SuggestedId == null ? null : _localization.GetLocalizedString("PlanNav.Changed");
            ShowPicker(request, notice);
            return;
        }

        if(choice == null || _repository.Document.GetElement(choice.UniqueId) is not ViewPlan plan
           || !RevitRepository.IsFloorPlan(plan, room)) {
            Fail(request, "PlanNav.Changed");
            return;
        }

        PlanChoice checkedPlan;
        try {
            checkedPlan = _catalog.Check(plan, room, section.Item, request.Issue);
        } catch(Exception error) when(IsNavigationError(error)) {
            Trace.TraceError(error.ToString());
            Fail(request, "PlanNav.Check");
            return;
        }

        if(!request.CanExecute(checkedPlan)) {
            if(request.Choice != null) {
                Fail(request, "PlanNav.Changed");
            } else {
                ShowPicker(request, GetNotice(checkedPlan, request));
            }

            return;
        }

        var confirmed = new PlanRequest(request.Issue, checkedPlan, request.Action);
        _opening = confirmed;
        _activated = null;
        _activation.Restart();
        if(checkedPlan.IsCurrent) {
            FinishActivation(room, section);
        } else {
            RequestActivation(plan, confirmed);
        }
    }

    // Не выдаёт недостоверную видимость или ошибку чтения за выход за границу обрезки.
    private string GetNotice(PlanChoice plan, PlanRequest request) {
        if(plan.Visibility != VisibilityState.Visible) {
            return plan.Name + " · " + plan.Reason;
        }

        string key = request.Issue == null ? "PlanNav.Partial" : "PlanNav.Outside";
        string text = _localization.GetLocalizedString(plan.CropKnown ? key : "PlanNav.Crop");
        return plan.Name + " · " + text;
    }

    // Передаёт управление Revit, не запрашивая немедленной смены вида внутри Idling.
    private void RequestActivation(ViewPlan plan, PlanRequest request) {
        try {
            var ui = _repository.ActiveUiDocument;
            _sourceView = ui.ActiveView?.Id;
            Picker?.SetOpening(plan.Name);
            ui.RequestViewChange(plan);
        } catch(Exception error) when(IsNavigationError(error)) {
            Trace.TraceError(error.ToString());
            Fail(request, "PlanNav.OpenDetail", error.Message);
        }
    }

    // В момент следующего Idling запрос может ещё находиться в очереди сообщений Revit.
    private void FinishActivation(Room room, ContourViewModel section) {
        var request = _opening!;
        try {
            var ui = _repository.ActiveUiDocument;
            if(_activated == false) {
                Fail(request, "PlanNav.OpenRefused");
                return;
            }

            if(ui.ActiveView is not ViewPlan plan || plan.UniqueId != request.Choice!.UniqueId) {
                if(_activated == true || ui.ActiveView?.Id != _sourceView) {
                    Fail(request, "PlanNav.Changed");
                } else {
                    WaitForView(request);
                }

                return;
            }

            if(!RevitRepository.IsFloorPlan(plan, room)) {
                Fail(request, "PlanNav.Changed");
                return;
            }

            using var viewport = ui.GetActiveUIView();
            if(viewport == null || viewport.ViewId != plan.Id) {
                WaitForView(request);
                return;
            }

            _opening = null;
            Complete(plan, room, section, request);
        } catch(Exception error) when(IsNavigationError(error)) {
            Trace.TraceError(error.ToString());
            Fail(request, "PlanNav.OpenDetail", error.Message);
        }
    }

    // Ограничивает ожидание потерянного события. Новый запрос на активацию при этом не отправляется.
    private void WaitForView(PlanRequest request) {
        if(_activation.Elapsed >= TimeSpan.FromSeconds(15)) {
            Fail(request, "PlanNav.OpenTimeout");
        }
    }

    // Приближает только сохранённую цель после появления окна нужного плана.
    private void Complete(ViewPlan plan, Room room, ContourViewModel section, PlanRequest request) {
        if(!request.Choice!.IsCurrent) {
            var row = _catalog.Check(plan, room, section.Item, request.Issue);
            if(!request.CanExecute(row)) {
                Fail(request, "PlanNav.Changed");
                return;
            }
        }

        if(request.Action is PlanAction.Zoom or PlanAction.Locate) {
            if(!TryZoom(plan, section.Item, request)) {
                Fail(request, "PlanNav.ZoomError");
                return;
            }

            if(request.Issue != null) {
                section.SelectedIssue = request.Issue;
            }
        }

        _resultView = plan.Id;
        _result = request.Action switch {
            PlanAction.Locate => "PlanNav.Located",
            PlanAction.Open => "PlanNav.Opened",
            _ => null
        };
        _afterZoom = request;
    }

    // Отказ в изменении масштаба отличается от отказа Revit открыть выбранный план.
    private bool TryZoom(ViewPlan plan, SpatialItem item, PlanRequest request) {
        try {
            return PlanViewport.TryZoom(_repository.ActiveUiDocument, plan, item, request);
        } catch(Exception error) when(error is Autodesk.Revit.Exceptions.ApplicationException
                                      or InvalidOperationException or ArgumentException) {
            Trace.TraceError(error.ToString());
            return false;
        }
    }

    // При ошибке прямой лупы даёт выбрать другой план, в открытом диалоге сохраняет фильтры.
    private void Fail(PlanRequest request, string key, string? detail = null) {
        _opening = null;
        _afterZoom = null;
        _result = null;
        if(Picker == null) {
            ShowPicker(request, null);
        }

        string text = detail == null
            ? _localization.GetLocalizedString(key)
            : _localization.GetLocalizedString(key, detail);
        Picker!.ShowError(text);
        _refreshPicker = true;
        _pausedAt = Picker.InteractionVersion;
    }

    // Обе лупы и кнопка выбора используют одну модель диалога с разными исходными целями.
    private void ShowPicker(PlanRequest request, string? notice) {
        var item = _section!.Item;
        _finding = request.Issue ?? item.Issues?.FirstOrDefault();
        Picker = new PlanPickerViewModel(item, request, _localization) {
            Notice = notice ?? string.Empty
        };
        _refreshPicker = true;
    }

    // Нельзя применить подтверждение из закрытого окна к следующему помещению.
    private void ClosePicker() {
        Picker = null;
        _pausedAt = null;
        _opening = null;
        _afterZoom = null;
        _finding = null;
    }

    // Ошибки контекста API и недействительного вида обрабатываются в окне подбора.
    private static bool IsNavigationError(Exception error) {
        return error is Autodesk.Revit.Exceptions.ApplicationException
            or InvalidOperationException or ArgumentException;
    }
}

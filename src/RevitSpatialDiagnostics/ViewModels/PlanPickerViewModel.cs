using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;

using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.ViewModels;

/// <summary>Выбор плана по снимкам Revit. Просмотр причин и фильтрация не активируют вид.</summary>
internal sealed class PlanPickerViewModel : BaseViewModel {
    private readonly ILocalizationService _localization;
    private readonly ContourIssue? _finding;
    private IReadOnlyList<PlanChoice> _plans = [];
    private ObservableCollection<PlanRowViewModel> _rows = [];
    private PlanRowViewModel? _selected;
    private PlanRequest? _pending;
    private string? _preferredId;
    private string? _priorityId;
    private string? _opening;
    private string _search = string.Empty;
    private string _notice = string.Empty;
    private string _error = string.Empty;
    private string _summary = string.Empty;
    private bool _onlySuitable;
    private bool _isIssue;
    private bool _isLoading;
    private bool _refreshing;
    private bool _isScanning;
    private bool _isStopped;
    private bool _ordered;

    /// <summary>Фиксирует помещение, исходную находку и способ открытия окна.</summary>
    public PlanPickerViewModel(SpatialItem item, PlanRequest request, ILocalizationService localization) {
        _localization = localization;
        Item = item;
        _finding = GetFinding(item, request);
        _isIssue = request.Issue != null;
        IsManual = request.Action == PlanAction.Select;
        _preferredId = request.Choice?.UniqueId;
        IssueName = GetIssueName();
        ConfirmCommand = RelayCommand.Create(Confirm, CanConfirm);
        ToggleScanCommand = RelayCommand.Create(ToggleScan, CanToggleScan);
    }

    public event EventHandler? CheckRequested;
    public event EventHandler? ViewportInvalidated;

    public SpatialItem Item { get; }
    public bool IsManual { get; }
    public bool IsCancelled { get; private set; }
    public bool CanEdit => _opening == null && _pending == null && !IsCancelled;
    public int InteractionVersion { get; private set; }
    public IReadOnlyList<string> VisiblePlanIds { get; private set; } = [];
    public PlanChoice? PriorityPlan => Selected?.Plan is { IsLoading: true } plan && plan.UniqueId == _priorityId
        ? plan
        : null;
    public ICommand ConfirmCommand { get; }
    public ICommand ToggleScanCommand { get; }
    public bool IsScanning => _isScanning;
    public bool IsStopped => _isStopped;
    public string ScanButtonText => _localization.GetLocalizedString(
        IsScanning ? "PlanPicker.Stop" : "PlanPicker.CheckAll");
    public string IssueName { get; }
    public ContourIssue? Issue => IsIssue ? _finding : null;
    public bool CanChangeTarget => !IsManual && _finding != null;
    public string TargetName => IsIssue ? IssueName : _localization.GetLocalizedString("PlanPicker.All");
    public string ActionText => _localization.GetLocalizedString(GetActionKey());
    public string EmptyText => _localization.GetLocalizedString(GetEmptyKey());

    public string Notice {
        get => _opening ?? GetNotice();
        set => RaiseAndSetIfChanged(ref _notice, value);
    }

    public string Error {
        get => _error;
        private set => RaiseAndSetIfChanged(ref _error, value);
    }

    public string Summary {
        get => _summary;
        private set => RaiseAndSetIfChanged(ref _summary, value);
    }

    public ObservableCollection<PlanRowViewModel> Rows {
        get => _rows;
        private set => RaiseAndSetIfChanged(ref _rows, value);
    }

    public PlanRowViewModel? Selected {
        get => _selected;
        set {
            if(!CanEdit || _refreshing || _selected == value) {
                return;
            }

            SetSelection(value);
            PreferSelection();
        }
    }

    public string Search {
        get => _search;
        set {
            if(CanEdit && _search != value) {
                RaiseAndSetIfChanged(ref _search, value ?? string.Empty);
                FilterRows();
            }
        }
    }

    public bool OnlySuitable {
        get => _onlySuitable;
        set {
            if(CanEdit && _onlySuitable != value) {
                RaiseAndSetIfChanged(ref _onlySuitable, value);
                FilterRows();
            }
        }
    }

    public bool IsOverview {
        get => !IsIssue;
        set => IsIssue = !value;
    }

    public bool IsIssue {
        get => _isIssue;
        set {
            if(!CanEdit || !CanChangeTarget || _isIssue == value) {
                return;
            }

            RaiseAndSetIfChanged(ref _isIssue, value);
            RaisePropertyChanged(nameof(Issue));
            RaisePropertyChanged(nameof(IsOverview));
            RaisePropertyChanged(nameof(TargetName));
            Notice = string.Empty;
            FilterRows();
        }
    }

    /// <summary>Отличает явный выбор плана от автоматического выделения первой строки.</summary>
    public void PreferSelection() {
        if(CanEdit && !_refreshing) {
            _preferredId = Selected?.Plan.UniqueId;
            _priorityId = _preferredId;
            RecordInteraction();
            if(PriorityPlan != null && VisiblePlanIds.Contains(_priorityId!)) {
                CheckRequested?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Во время прокрутки окно немедленно отзывает предыдущий список разрешённых строк.</summary>
    public void SetViewport(IReadOnlyList<string> ids) {
        VisiblePlanIds = ids;
        if(CanEdit && !IsStopped && !IsScanning && ids.Count > 0
           && Rows.Any(row => row.Plan.IsLoading && ids.Contains(row.Plan.UniqueId))) {
            CheckRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>После ручной остановки прокрутка снова разрешает проверять только видимую часть списка.</summary>
    public void ScrollStarted() {
        if(CanEdit && (IsStopped || Error.Length > 0)) {
            RecordInteraction();
        }
    }

    /// <summary>Сохраняет контекст и блокирует повторные действия до ответа Revit.</summary>
    public void SetOpening(string? name) {
        _opening = name == null ? null : _localization.GetLocalizedString("PlanNav.Opening", name);
        RaisePropertyChanged(nameof(Notice));
        RefreshActions();
    }

    /// <summary>Принимает очередную порцию результатов без сброса фильтров и выбранного вручную вида.</summary>
    public void Update(IReadOnlyList<PlanChoice> plans, bool isLoading) {
        bool continuing = _isLoading;
        _plans = plans;
        _isLoading = isLoading;
        if(!isLoading) {
            SetScanState(false, false);
        }

        Summary = GetSummary();
        RefreshRows(continuing);
    }

    /// <summary>Сохраняет список и выделение при ошибке активации, приближения или показа графики.</summary>
    public void ShowError(string message) {
        SetScanState(false, false);
        Error = message;
        _preferredId = Selected?.Plan.UniqueId ?? _preferredId;
        SetOpening(null);
    }

    /// <summary>Возвращает только подтверждённый запрос и сразу удаляет его из очереди.</summary>
    public PlanRequest? TakeRequest() {
        var request = _pending;
        _pending = null;
        if(request != null) {
            RefreshActions();
        }

        return request;
    }

    /// <summary>Отменяет переход, в том числе в промежутке между нажатием и следующим Idling.</summary>
    public void Cancel() {
        _pending = null;
        IsCancelled = true;
        SetScanState(false, false);
        VisiblePlanIds = [];
        RefreshActions();
    }

    // При остановке сохраняет исходное пояснение к лупе до следующего ручного действия.
    private string GetNotice() {
        return IsStopped ? _localization.GetLocalizedString("PlanPicker.Stopped") : _notice;
    }

    // Полный обход доступен до последнего проверенного плана независимо от фильтра и поиска.
    private bool CanToggleScan() {
        return CanEdit && _isLoading;
    }

    // Запрос обрабатывается в контексте Revit, между двумя вызовами можно остановить очередь.
    private void ToggleScan() {
        if(!CanToggleScan()) {
            return;
        }

        RecordInteraction();
        SetScanState(!IsScanning, IsScanning);
        if(IsScanning) {
            CheckRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    // Выбор, фильтры и результаты не зависят от режима прохождения очереди.
    private void SetScanState(bool scanning, bool stopped) {
        if(_isScanning == scanning && _isStopped == stopped) {
            return;
        }

        _isScanning = scanning;
        _isStopped = stopped;
        RaisePropertyChanged(nameof(IsScanning));
        RaisePropertyChanged(nameof(IsStopped));
        RaisePropertyChanged(nameof(Notice));
        RaisePropertyChanged(nameof(ScanButtonText));
        CommandManager.InvalidateRequerySuggested();
    }

    // До новой раскладки совпадения поиска не дают права на дорогостоящий обход всех найденных строк.
    private void FilterRows() {
        RecordInteraction();
        VisiblePlanIds = [];
        _priorityId = null;
        RefreshRows();
        ViewportInvalidated?.Invoke(this, EventArgs.Empty);
    }

    // Позволяет отличить действия пользователя от автоматического обновления списка после ошибки.
    private void RecordInteraction() {
        InteractionVersion++;
        if(IsStopped) {
            SetScanState(false, false);
        }

        Error = string.Empty;
    }

    // При передаче запроса в Revit состояние кнопки меняется даже без новой строки.
    private void RefreshActions() {
        RaisePropertyChanged(nameof(CanEdit));
        CommandManager.InvalidateRequerySuggested();
    }

    // У общей лупы в качестве второй цели доступна первая находка помещения.
    private static ContourIssue? GetFinding(SpatialItem item, PlanRequest request) {
        return request.Issue ?? item.Issues?.FirstOrDefault();
    }

    // Короткое название одной находки для переключателя и заголовка столбца.
    private string GetIssueName() {
        if(_finding == null) {
            return string.Empty;
        }

        string key = _finding.Finding?.Kind switch {
            ContourIssueKind.Gap => "PlanPicker.Gap",
            ContourIssueKind.Crossing => "PlanPicker.Crossing",
            ContourIssueKind.Overlap => "PlanPicker.Overlap",
            _ => "PlanPicker.Finding"
        };
        return string.Format(_localization.GetLocalizedString(key), _finding.Number);
    }

    // Сводка всегда относится ко всему этажу. Непроверенные планы не считаются неопределёнными.
    private string GetSummary() {
        int total = _plans.Count;
        int visible = _plans.Count(plan => !plan.IsLoading && plan.Visibility == VisibilityState.Visible);
        if(_isLoading) {
            int count = _plans.Count(plan => !plan.IsLoading);
            return _localization.GetLocalizedString(GetProgressKey(visible), visible, count, total);
        }

        int unknown = _plans.Count(plan => plan.Visibility == VisibilityState.Unknown);
        string key = total % 10 == 1 && total % 100 != 11 ? "PlanPicker.SummaryOne" : "PlanPicker.Summary";
        string result = string.Format(_localization.GetLocalizedString(key), visible, total);
        if(unknown == 0) {
            return result;
        }

        string extra = string.Format(_localization.GetLocalizedString("PlanPicker.UncertainCount"), unknown);
        return $"{result} · {extra}";
    }

    // В русском языке одинаковые окончания для 1 и 21, в английском только 1 требует единственного числа.
    private static string GetProgressKey(int visible) {
        if(visible == 1) {
            return "PlanPicker.ProgressOne";
        }

        return visible % 10 == 1 && visible % 100 != 11 ? "PlanPicker.ProgressEndingOne" : "PlanPicker.Progress";
    }

    // Различает отсутствие планов уровня и пустую выдачу после фильтра.
    private string GetEmptyKey() {
        return _plans.Count == 0 ? "PlanPicker.Empty" : "PlanPicker.NoMatches";
    }

    // После быстрой проверки порядок фиксируется, чтобы новый результат не сдвигал просматриваемые строки.
    private void RefreshRows(bool continuing = false) {
        string query = Search.Trim();
        var existing = continuing ? Rows.ToDictionary(row => row.Plan) : null;
        var matches = _plans
            .Where(plan => plan.Name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)
            .Select(plan => GetRow(plan, existing))
            .Where(row => !OnlySuitable || row.IsSuitable || row.IsCandidate);
        var rows = OrderRows(matches, continuing);
        string? keepId = _preferredId ?? Selected?.Plan.UniqueId;
        _refreshing = true;
        try {
            if(existing != null && rows.Any(row => existing.ContainsKey(row.Plan))) {
                MergeRows(rows);
            } else {
                Rows = new ObservableCollection<PlanRowViewModel>(rows);
            }

            var selected = rows.FirstOrDefault(row => row.Plan.UniqueId == keepId);
            SetSelection(selected ?? rows.FirstOrDefault());
            RaisePropertyChanged(nameof(EmptyText));
        } finally {
            _refreshing = false;
        }
    }

    // Поиск, смена цели или новая выдача заново поднимают подходящие и открытые виды.
    private List<PlanRowViewModel> OrderRows(IEnumerable<PlanRowViewModel> matches, bool continuing) {
        bool prepared = _plans.All(plan => !plan.IsLoading || plan.IsPrechecked);
        if(continuing && _ordered && prepared) {
            var positions = Rows
                .Select((row, index) => new { row.Plan.UniqueId, Index = index })
                .ToDictionary(entry => entry.UniqueId, entry => entry.Index);
            return matches
                .OrderBy(row => positions.TryGetValue(row.Plan.UniqueId, out int index) ? index : int.MaxValue)
                .ToList();
        }

        _ordered = prepared;
        return matches
            .OrderByDescending(row => row.IsSuitable)
            .ThenByDescending(row => !row.Plan.IsLoading && row.Plan.Visibility == VisibilityState.Visible)
            .ThenByDescending(row => row.IsCandidate)
            .ThenByDescending(row => row.Plan.IsCurrent)
            .ThenByDescending(row => row.Plan.IsOpen)
            .ThenBy(row => row.Plan.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    // В течение одной проверки каталог заменяет только обработанные снимки.
    private PlanRowViewModel GetRow(PlanChoice plan, Dictionary<PlanChoice, PlanRowViewModel>? existing) {
        if(existing != null && existing.TryGetValue(plan, out var row) && row.WasLoading == plan.IsLoading) {
            return row;
        }

        return new PlanRowViewModel(plan, Issue, IsManual, _localization);
    }

    // Сохраняет прокрутку и фокус таблицы, когда очередные планы переходят из ожидающих в проверенные.
    private void MergeRows(List<PlanRowViewModel> rows) {
        if(rows.Count == Rows.Count && Rows.Select(row => row.Plan.UniqueId)
           .SequenceEqual(rows.Select(row => row.Plan.UniqueId))) {
            for(int i = 0; i < rows.Count; i++) {
                if(Rows[i] != rows[i]) {
                    Rows[i] = rows[i];
                }
            }

            return;
        }

        var remaining = new HashSet<PlanRowViewModel>(rows);
        for(int i = Rows.Count - 1; i >= 0; i--) {
            if(!remaining.Contains(Rows[i])) {
                Rows.RemoveAt(i);
            }
        }

        // Порядок прежних строк относительно друг друга не меняется.
        for(int i = 0; i < rows.Count; i++) {
            if(i == Rows.Count || Rows[i] != rows[i]) {
                Rows.Insert(i, rows[i]);
            }
        }
    }

    // При смене строки одновременно обновляет доступность кнопки и её подпись.
    private void SetSelection(PlanRowViewModel? row) {
        RaiseAndSetIfChanged(ref _selected, row, nameof(Selected));
        RaisePropertyChanged(nameof(ActionText));
        CommandManager.InvalidateRequerySuggested();
    }

    // Название действия объясняет, произойдёт ли приближение после активации.
    private string GetActionKey() {
        if(IsManual) {
            return "PlanPicker.Choose";
        }

        if(Selected?.Request.Action == PlanAction.Open) {
            return "PlanPicker.Open";
        }

        if(Selected?.Request.Action == PlanAction.Locate) {
            return "PlanPicker.Locate";
        }

        if(!IsIssue) {
            return "PlanPicker.ShowAll";
        }

        return Issue?.Finding?.Kind switch {
            ContourIssueKind.Gap => "PlanPicker.ShowGap",
            ContourIssueKind.Crossing => "PlanPicker.ShowCrossing",
            ContourIssueKind.Overlap => "PlanPicker.ShowOverlap",
            _ => "PlanPicker.ShowIssue"
        };
    }

    // Текущий план без доступной цели уже открыт, повторная активация не даст результата.
    private bool CanConfirm() {
        var row = Selected;
        return CanEdit && row != null && row.Request.CanExecute(row.Plan)
            && (row.Request.Action != PlanAction.Open || !row.Plan.IsCurrent);
    }

    // Оставляет фактический переход обработчику Idling исходного документа.
    private void Confirm() {
        if(CanConfirm()) {
            SetScanState(false, false);
            Error = string.Empty;
            _pending = Selected?.Request;
            RefreshActions();
        }
    }
}

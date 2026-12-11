using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;

using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Session;
using RevitLintelsManager.Services.Settings;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.ViewModels;

internal sealed class ManagerViewModel : BaseViewModel, IDisposable {
    private readonly HashSet<ManagerItemKey> _deletionCandidates = new();
    private readonly Dispatcher _dispatcher;
    private readonly HashSet<ManagerGroupKey> _expandedGroups = new();
    private readonly Dictionary<ManagerItemKey, ManagerItemState> _hiddenState = new();
    private readonly ILocalizationService _localization;
    private readonly Dictionary<string, ManagerDiagnostic> _processingIssues = new();
    private readonly IManagerRequestDispatcher _requests;
    private readonly Dictionary<ManagerItemViewModel, string[]> _searchValues = new();
    private readonly VisibleRowCollection _visibleRows = new();
    private int _correctCount;
    private ManagerGroupKey? _currentGroupKey;
    private ManagerItemKey? _currentItemKey;
    private ManagerRowViewModel _currentRow;
    private bool _disposed;
    private HashSet<ManagerElementViewModel> _elements = new();
    private int _filteredCount;
    private IReadOnlyList<ManagerGroupViewModel> _filteredGroups = Array.Empty<ManagerGroupViewModel>();
    private bool _firstRead = true;
    private int _fixedCount;
    private IReadOnlyList<ManagerGroupViewModel> _groups = Array.Empty<ManagerGroupViewModel>();
    private bool _isBlocked;
    private bool _isNavigating;
    private bool _isProcessing;
    private bool _isRefreshing;
    private Dictionary<ManagerItemKey, ManagerItemViewModel> _items = new();
    private ManagerDocumentContext _lastContext;
    private ManagerGroupViewModel _markedGroup;
    private bool _modelIsDirty;
    private string _navigationError;
    private int _processingCount;
    private bool _processingStopped;
    private ManagerScope _projectionScope;
    private string _readError;
    private ManagerResultFilter _resultFilter;
    private string _searchText;
    private int _selectedCount;
    private ManagerScopeViewModel _selectedScope;
    private bool _updatingResults;
    private int _warningCount;

    /// <summary>Создаёт команды окна без непосредственных зависимостей от Revit API.</summary>
    public ManagerViewModel(
        ManagerSessionState state,
        ISettingsCommandFactory commands,
        IManagerRequestDispatcher requests,
        Dispatcher dispatcher,
        ILocalizationService localization) {
        State = state;
        _requests = requests;
        _dispatcher = dispatcher;
        _localization = localization;
        Scopes = System.Enum.GetValues(typeof(ManagerScope))
            .Cast<ManagerScope>()
            .Select(scope => new ManagerScopeViewModel(scope, localization))
            .ToList()
            .AsReadOnly();
        _selectedScope = Scopes
            .First(scope => scope.Scope == ManagerScope.Project);
        VisibleRows = new ReadOnlyObservableCollection<ManagerRowViewModel>(_visibleRows);
        RefreshCommand = commands.CreateAsync(RefreshContextAsync, () => CanEditRows);
        ProcessCommand = commands.CreateAsync(
            ProcessRowsAsync,
            () => ProcessingRequested is not null
                  && _processingCount > 0
                  && HasCurrentAnalysis());
        NavigateCommand = commands.CreateAsync<ManagerRowViewModel>(
            NavigateAsync,
            row => CanEditRows
                   && row is not null
                   && _visibleRows.Contains(row)
                   && GetNavigationKeys(row)
                       .Any());
        CloseCommand = commands.Create(() => CloseRequested?.Invoke(), () => !_isProcessing);
        SelectScopeCommand = commands.Create<ManagerScopeViewModel>(SelectScope, _ => CanChangeScope);
        SelectResultFilterCommand = commands.Create<ManagerResultFilter>(SelectResultFilter, _ => CanEditRows);
        ToggleAllRowsCommand = commands.Create(ToggleAllRows, () => CanEditRows && _filteredCount > 0);
        CollapseGroupCommand = commands.Create<ManagerItemViewModel>(CollapseGroup, _ => CanEditRows);
        ShowInformationCommand = commands.Create<ManagerElementViewModel>(
            element => ShowDetails(element, false),
            element => CanEditRows && element.ShowInformation && ContainsElement(element));
        ShowWarningsCommand = commands.Create<ManagerElementViewModel>(
            element => ShowDetails(element, true),
            element => CanEditRows && element.ShowStatus && ContainsElement(element));
    }

    public ManagerSessionState State { get; }
    public ReadOnlyObservableCollection<ManagerRowViewModel> VisibleRows { get; }
    public IReadOnlyList<ManagerScopeViewModel> Scopes { get; }

    public ManagerScopeViewModel SelectedScope {
        get => _selectedScope;
        private set => RaiseAndSetIfChanged(ref _selectedScope, value);
    }

    public ICommand CloseCommand { get; }
    public ICommand SelectScopeCommand { get; }
    public ICommand SelectResultFilterCommand { get; }
    public ICommand ToggleAllRowsCommand { get; }
    public ICommand CollapseGroupCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand ProcessCommand { get; }
    public ICommand NavigateCommand { get; }
    public ICommand ShowInformationCommand { get; }
    public ICommand ShowWarningsCommand { get; }
    public bool CanChangeScope => CanEditRows;

    public string SearchText {
        get => _searchText;
        set {
            if(string.Equals(_searchText, value, StringComparison.Ordinal)) {
                return;
            }

            RaiseAndSetIfChanged(ref _searchText, value);
            RefreshFilteredRows();
        }
    }

    public bool IsAllResultsFilter => _resultFilter == ManagerResultFilter.All;
    public bool IsFixedResultsFilter => _resultFilter == ManagerResultFilter.Fixed;
    public bool IsWarningResultsFilter => _resultFilter == ManagerResultFilter.Warning;
    public bool IsCorrectResultsFilter => _resultFilter == ManagerResultFilter.Correct;
    public string AllResultsText => FormatResultCount("Manager.FilterAll", _items.Count);
    public string FixedResultsText => FormatResultCount("Manager.FilterFixed", _fixedCount);
    public string WarningResultsText => FormatResultCount("Manager.FilterWarning", _warningCount);
    public string CorrectResultsText => FormatResultCount("Manager.FilterCorrect", _correctCount);

    public bool? AreAllRowsChecked =>
        _selectedCount == 0
            ? false
            : _selectedCount == _filteredCount
                ? true
                : null;

    public string ProcessText =>
        string.Format(
            CultureInfo.CurrentCulture,
            _localization.GetLocalizedString("Manager.ProcessCount"),
            _processingCount);

    public bool CanEditRows => !_disposed && !IsBlocked && !State.IsClosing && !IsBusy;
    public bool IsBusy => IsRefreshing || _isNavigating || _isProcessing;

    public string GeneralMessage =>
        State.IsClosing
            ? _localization.GetLocalizedString("Manager.Closing")
            : IsBlocked
                ? _localization.GetLocalizedString("Manager.DocumentChanged")
                : _isProcessing
                    ? _localization.GetLocalizedString("Processing.Batch")
                    : _processingStopped
                        ? _localization.GetLocalizedString("Processing.BatchAborted")
                        : IsRefreshing
                            ? _localization.GetLocalizedString("Manager.Busy")
                            : _isNavigating
                                ? _localization.GetLocalizedString("Manager.Navigating")
                                : _navigationError is not null
                                    ? _navigationError
                                    : _readError is not null
                                        ? GetReadErrorMessage()
                                        : _modelIsDirty
                                            ? _localization.GetLocalizedString("Manager.DataOutdated")
                                            : _filteredCount == 0 && _groups.Count > 0
                                                ? _localization.GetLocalizedString("Manager.FilterEmpty")
                                                : GetProjectMessage();

    public bool HasGeneralMessage => GeneralMessage is not null;

    public ManagerDocumentContext LastContext {
        get => _lastContext;
        private set => RaiseAndSetIfChanged(ref _lastContext, value);
    }

    public bool IsRefreshing {
        get => _isRefreshing;
        private set {
            RaiseAndSetIfChanged(ref _isRefreshing, value);
            RaisePropertyChanged(nameof(CanEditRows));
            NotifyPresentationState();
        }
    }

    public bool IsBlocked {
        get => _isBlocked;
        private set => RaiseAndSetIfChanged(ref _isBlocked, value);
    }

    /// <summary>Снимает подписки менеджера и групп при освобождении контейнера сессии.</summary>
    public void Dispose() {
        if(_disposed) {
            return;
        }

        _disposed = true;
        _isRefreshing = false;
        _isNavigating = false;
        DetailsDismissRequested?.Invoke();
        foreach(var group in _groups) {
            group.StateChanged -= OnGroupStateChanged;
            group.ExpansionChanged -= OnGroupExpansionChanged;
            group.Dispose();
        }

        _groups = Array.Empty<ManagerGroupViewModel>();
        _filteredGroups = Array.Empty<ManagerGroupViewModel>();
        _searchValues.Clear();
        _items.Clear();
        _hiddenState.Clear();
        _processingIssues.Clear();
        _deletionCandidates.Clear();
        _elements.Clear();
        _expandedGroups.Clear();
        _visibleRows.Clear();
        SetCurrentRow(null);
        LastContext = null;
        CloseRequested = null;
        DetailsRequested = null;
        DetailsDismissRequested = null;
        ProjectionChanging = null;
        ProjectionChanged = null;
    }

    public event Action CloseRequested;
    public event Func<ProcessingPlan, Task<ProcessingBatchResult>> ProcessingRequested;
    public event Action<ManagerDetailsViewModel> DetailsRequested;
    public event Action DetailsDismissRequested;
    public event Action<ManagerScope> ProjectionChanging;
    public event Action<ManagerScope> ProjectionChanged;

    /// <summary>Загружает исходный диапазон до начала работы с окном.</summary>
    public Task LoadInitialContextAsync() {
        return RefreshCommand.CanExecute(null)
            ? RefreshContextAsync()
            : Task.CompletedTask;
    }

    /// <summary>Блокирует конфликтующие команды до публикации окончательного исхода пакета.</summary>
    public void SetProcessing(bool processing) {
        _isProcessing = processing;
        if(processing) {
            DetailsDismissRequested?.Invoke();
        }

        RaisePropertyChanged(nameof(CanEditRows));
        NotifyPresentationState();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Фиксирует отмеченных детей действующих фильтров независимо от раскрытия групп.</summary>
    public ProcessingPlan CreateProcessingPlan() {
        var context = LastContext;
        if(!HasCurrentAnalysis()) {
            return null;
        }

        var operations = _filteredGroups
            .SelectMany(group => group.FilteredItems)
            .Where(item => item.IsProcessingSelected)
            .Select(item => {
                var snapshot = item.Snapshot;
                LintelCalculation calculation = null;
                if(snapshot.Key.OpeningUniqueId is string openingId) {
                    context.Project.Calculations.TryGetValue(openingId, out calculation);
                }

                return new ProcessingOperation(
                    snapshot.Key,
                    item.CurrentAction,
                    snapshot.GroupKey.OpeningTypeUniqueId,
                    snapshot.GroupKey.LintelTypeUniqueId,
                    calculation?.Type?.UniqueId,
                    snapshot.Corrections);
            });
        return ProcessingPlan.Create(context.DocumentToken, context.Generation, operations);
    }

    // Допускает обработку только актуальных результатов исходного документа.
    private bool HasCurrentAnalysis() {
        return CanEditRows
               && !_processingStopped
               && !_modelIsDirty
               && LastContext?.AnalyzedRows is not null
               && IsCurrentResponse(LastContext.DocumentToken, LastContext.Generation);
    }

    // После одного подтверждённого плана заново читает актуальные данные того же диапазона.
    private async Task ProcessRowsAsync() {
        var plan = CreateProcessingPlan();
        var process = ProcessingRequested;
        if(process is null
           || plan is null
           || plan.Operations.Count == 0) {
            return;
        }

        var result = await process(plan);
        if(result is null
           || _disposed
           || State.IsClosing) {
            return;
        }

        foreach(var row in result.Operations) {
            RecordResult(row);
        }

        InvalidateModel([]);
        _processingStopped |= result.Status is ProcessingStatus.Fatal or ProcessingStatus.Pending;
        if(_processingStopped || State.IsBlocked) {
            if(_processingStopped && LastContext?.AnalyzedRows is { } lastRows) {
                SetItems(
                    lastRows
                        .Select(CreateAnalyzedRow)
                        .ToList(),
                    _projectionScope,
                    true);
            }

            NotifyPresentationState();
            CommandManager.InvalidateRequerySuggested();
            return;
        }

        await RefreshContextAsync();
    }

    // Успехи получают новый DefaultAction. Причина отказа или пропуска доступна по обеим сторонам пары.
    private void RecordResult(ProcessingResult result) {
        var key = result.Operation.Key;
        if(result.Status == ProcessingStatus.Succeeded) {
            ForgetCompleted(key);
            if(result.InstalledPairKey is { } installed) {
                ForgetCompleted(installed);
            }
        } else if(result.Status is ProcessingStatus.Failed or ProcessingStatus.Fatal or ProcessingStatus.Skipped) {
            string messageKey = result.Status == ProcessingStatus.Skipped
                ? "Processing.RowSkipped"
                : "Processing.RowFailed";
            var issue = new ManagerDiagnostic(
                messageKey,
                [
                    result.UserMessage
                    ?? _localization.GetLocalizedString("Manager.DiagnosticUnavailable")
                ]);
            if(key.OpeningUniqueId is string opening) {
                _processingIssues[opening] = issue;
            }

            if(key.LintelUniqueId is string lintel) {
                _processingIssues[lintel] = issue;
            }
        }
    }

    // Сбрасывает сохранённое назначение и ошибку строки после успешной записи.
    private void ForgetCompleted(ManagerItemKey key) {
        _items.Remove(key);
        _hiddenState.Remove(key);
        if(key.OpeningUniqueId is string opening) {
            _processingIssues.Remove(opening);
        }

        if(key.LintelUniqueId is string lintel) {
            _processingIssues.Remove(lintel);
        }
    }

    /// <summary>Помечает отображаемые данные устаревшими и запоминает кандидатов на удаление.</summary>
    public void InvalidateModel(IEnumerable<long> deletedIds) {
        var deleted = new HashSet<long>(deletedIds);
        if(deleted.Count > 0) {
            CollectDeletionCandidates(deleted);
        }

        if(!_firstRead
           && !_modelIsDirty) {
            _modelIsDirty = true;
            CommandManager.InvalidateRequerySuggested();
            RaisePropertyChanged(nameof(GeneralMessage));
            RaisePropertyChanged(nameof(HasGeneralMessage));
        }
    }

    /// <summary>Сверяет прочитанные строки и публикует группы выбранного диапазона.</summary>
    /// <param name="items">Строки, полученные от источника для сверки.</param>
    /// <param name="scope">Диапазон публикуемой проекции.</param>
    /// <param name="retainUnseen">Сохранять состояние строк вне прочитанной выборки.</param>
    public void SetItems(IReadOnlyList<ManagerItemViewModel> items, ManagerScope scope, bool retainUnseen = false) {
        ReconcileItemStates(items, retainUnseen);

        var previousGroups = _groups
            .ToDictionary(group => group.Key);
        var groups = new List<ManagerGroupViewModel>();
        foreach(var group in items
                    .GroupBy(item => item.Snapshot.GroupKey)) {
            var children = group
                .ToList();
            if(previousGroups.TryGetValue(group.Key, out var previous)
               && previous.Items
                   .SequenceEqual(children)) {
                groups.Add(previous);
                continue;
            }

            var first = children[0];
            var created = new ManagerGroupViewModel(
                group.Key,
                first.Opening.Element,
                first.Lintel.Element,
                children,
                _localization) { IsExpanded = _expandedGroups.Contains(group.Key) };
            created.StateChanged += OnGroupStateChanged;
            created.ExpansionChanged += OnGroupExpansionChanged;
            groups.Add(created);
        }

        if(scope == _projectionScope
           && _groups
               .SequenceEqual(groups)) {
            return;
        }

        ProjectionChanging?.Invoke(_projectionScope);
        if(scope != _projectionScope) {
            DetailsDismissRequested?.Invoke();
        }

        var retainedGroups = new HashSet<ManagerGroupViewModel>(groups);
        foreach(var group in _groups
                    .Where(group => !retainedGroups.Contains(group))) {
            group.Dispose();
        }

        _projectionScope = scope;
        _groups = groups.AsReadOnly();
        RestoreCurrentRow();
        _searchValues.Clear();
        _elements = new HashSet<ManagerElementViewModel>(
            _groups
                .SelectMany(group =>
                    new[] { group.Opening, group.Lintel }
                        .Concat(
                            group.Items
                                .SelectMany(item => new[] { item.Opening, item.Lintel }))));
        UpdateResultCounts();
        ApplyResultFilters();
        ProjectionChanged?.Invoke(scope);
    }

    /// <summary>Отмечает строку, с которой пользователь взаимодействует в текущем диапазоне.</summary>
    internal void MarkCurrentRow(ManagerRowViewModel row) {
        if(!CanEditRows || ReferenceEquals(_currentRow, row) || !_visibleRows.Contains(row)) {
            return;
        }

        _currentItemKey = (row as ManagerItemViewModel)?.Snapshot.Key;
        _currentGroupKey = (row as ManagerGroupViewModel)?.Key;
        SetCurrentRow(row);
    }

    // Восстанавливает отметку после обновления снимков, в том числе у проёма после удаления перемычки.
    private void RestoreCurrentRow() {
        if(_currentItemKey is not { } key) {
            SetCurrentRow(_currentGroupKey is { } groupKey
                ? _groups.FirstOrDefault(group => group.Key.Equals(groupKey))
                : null);
            return;
        }

        if(!_items.TryGetValue(key, out var item)) {
            item = _items.Values.FirstOrDefault(row =>
                key.OpeningUniqueId is not null && row.Snapshot.Key.OpeningUniqueId == key.OpeningUniqueId);
            item ??= _items.Values.FirstOrDefault(row =>
                key.LintelUniqueId is not null && row.Snapshot.Key.LintelUniqueId == key.LintelUniqueId);
            _currentItemKey = item?.Snapshot.Key ?? key;
        }

        SetCurrentRow(item);
    }

    // У дочерней строки оставляет отметку и на заголовке её группы.
    private void SetCurrentRow(ManagerRowViewModel row) {
        if(_currentRow is ManagerItemViewModel previous && !ReferenceEquals(previous, row)) {
            previous.IsCurrent = false;
        }

        _currentRow = row;
        var group = row as ManagerGroupViewModel;
        if(row is ManagerItemViewModel item) {
            item.IsCurrent = true;
            group = _groups.FirstOrDefault(candidate => candidate.Key.Equals(item.Snapshot.GroupKey));
        }

        if(ReferenceEquals(_markedGroup, group)) {
            return;
        }

        if(_markedGroup is not null) {
            _markedGroup.IsCurrent = false;
        }

        _markedGroup = group;
        if(group is not null) {
            group.IsCurrent = true;
        }
    }

    // Хранит объекты представления только для текущей выборки и восстанавливает состояние по ключу строки.
    private void ReconcileItemStates(IReadOnlyList<ManagerItemViewModel> items, bool retainUnseen) {
        var replacement = items
            .ToDictionary(item => item.Snapshot.Key);
        foreach(var item in items) {
            var key = item.Snapshot.Key;
            if(_items.TryGetValue(key, out var previous)) {
                if(!ReferenceEquals(previous, item)) {
                    item.RestoreState(previous.CaptureState());
                }
            } else if(_hiddenState.TryGetValue(key, out var state)) {
                item.RestoreState(state);
                _hiddenState.Remove(key);
            }
        }

        if(retainUnseen) {
            foreach(var previous in _items) {
                if(!replacement.ContainsKey(previous.Key)) {
                    _hiddenState[previous.Key] = previous.Value.CaptureState();
                }
            }
        } else {
            _hiddenState.Clear();
        }

        _items = replacement;
        _expandedGroups.IntersectWith(
            items
                .Select(item => item.Snapshot.GroupKey)
                .Concat(
                    _hiddenState.Values
                        .Select(state => state.GroupKey)));
    }

    // Сопоставляет числовые ID из события с известными ключами, которые проверит следующий запрос.
    private void CollectDeletionCandidates(HashSet<long> deleted) {
        foreach(var row in _items) {
            if(IsDeletionCandidate(row.Value.CaptureState(), deleted)) {
                _deletionCandidates.Add(row.Key);
            }
        }

        foreach(var row in _hiddenState) {
            if(IsDeletionCandidate(row.Value, deleted)) {
                _deletionCandidates.Add(row.Key);
            }
        }
    }

    // У пары достаточно проверить исчезновение любого из её элементов.
    private static bool IsDeletionCandidate(ManagerItemState state, HashSet<long> deleted) {
        return (state.OpeningId is long openingId
                && deleted.Contains(openingId))
               || (state.LintelId is long lintelId
                   && deleted.Contains(lintelId));
    }

    /// <summary>Применяет проверенное в API-контексте состояние исходного документа.</summary>
    public void SetBlocked(bool isBlocked) {
        if(IsBlocked == isBlocked
           && !State.IsClosing) {
            return;
        }

        State.IsBlocked = isBlocked;
        IsBlocked = isBlocked;
        RaisePropertyChanged(nameof(CanEditRows));
        NotifyPresentationState();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Обновляет подписи существующих строк при смене языка платформы.</summary>
    public void RefreshLocalization() {
        DetailsDismissRequested?.Invoke();
        foreach(var scope in Scopes) {
            scope.RefreshLocalization();
        }

        foreach(var group in _groups) {
            group.RefreshLocalization(_localization);
        }

        foreach(var item in _items.Values) {
            item.RefreshLocalization(_localization);
        }

        _searchValues.Clear();
        if(!string.IsNullOrWhiteSpace(_searchText)) {
            RefreshFilteredRows();
        }

        NotifyResultCounts();
        RaisePropertyChanged(nameof(ProcessText));
        RaisePropertyChanged(nameof(GeneralMessage));
        RaisePropertyChanged(nameof(HasGeneralMessage));
    }

    // Сворачивает группу, которой принадлежит актуальная дочерняя строка.
    private void CollapseGroup(ManagerItemViewModel item) {
        if(FindVisibleRow(null, item.Snapshot.GroupKey) is ManagerGroupViewModel { IsExpanded: true } group
           && group.FilteredItems
               .Contains(item)) {
            group.IsExpanded = false;
        }
    }

    // Синхронизирует раскрытие CardExpander и список видимых строк.
    private void OnGroupExpansionChanged(ManagerGroupViewModel group) {
        DetailsDismissRequested?.Invoke();
        if(group.IsExpanded) {
            _expandedGroups.Add(group.Key);
        } else {
            _expandedGroups.Remove(group.Key);
        }

        int groupIndex = _visibleRows.IndexOf(group);
        if(groupIndex < 0) {
            return;
        }

        bool replaceRows = group.Count > PluginConfig.SystemPluginConfig.MaximumIncrementalChanges;
        bool restoreScroll = replaceRows || !group.IsExpanded;
        if(restoreScroll) {
            ProjectionChanging?.Invoke(_projectionScope);
        }

        if(replaceRows) {
            _visibleRows.ReplaceRows(CreateVisibleRows());
        } else {
            int index = groupIndex + 1;
            foreach(var item in group.FilteredItems) {
                if(group.IsExpanded) {
                    _visibleRows.Insert(index++, item);
                } else {
                    _visibleRows.RemoveAt(index);
                }
            }
        }

        if(restoreScroll) {
            ProjectionChanged?.Invoke(_projectionScope);
        }
    }

    // Отбрасывает команды со старым DataContext после замены или recycling строки.
    private bool ContainsElement(ManagerElementViewModel element) {
        return _elements.Contains(element);
    }

    // Запоминает устойчивый ключ строки, из которой открыто мини-окно.
    private void ShowDetails(ManagerElementViewModel element, bool warnings) {
        var row = _visibleRows
            .FirstOrDefault(row => ReferenceEquals(row.Opening, element)
                                   || ReferenceEquals(row.Lintel, element));
        if(row is not null) {
            DetailsRequested?.Invoke(
                new ManagerDetailsViewModel(
                    element,
                    warnings,
                    _localization,
                    (row as ManagerItemViewModel)?.Snapshot.Key,
                    (row as ManagerGroupViewModel)?.Key));
        }
    }

    /// <summary>Находит актуальные сведения мини-окна или возвращает null для исчезнувшей строки.</summary>
    public ManagerDetailsViewModel UpdateDetails(ManagerDetailsViewModel previous) {
        var row = FindVisibleRow(previous.ItemKey, previous.GroupKey);
        var element = previous.IsOpening
            ? row?.Opening
            : row?.Lintel;
        bool canShow = !IsBlocked
                       && !State.IsClosing
                       && (previous.IsWarnings
                           ? element?.ShowStatus == true
                           : element?.ShowInformation == true);
        return canShow
            ? new ManagerDetailsViewModel(
                element,
                previous.IsWarnings,
                _localization,
                previous.ItemKey,
                previous.GroupKey)
            : null;
    }

    /// <summary>Находит видимую строку для восстановления выбора и мини-окна.</summary>
    public ManagerRowViewModel FindVisibleRow(ManagerItemKey? itemKey, ManagerGroupKey? groupKey) {
        if(itemKey is ManagerItemKey item
           && _items.TryGetValue(item, out var row)) {
            return _visibleRows.Contains(row)
                ? row
                : null;
        }

        return groupKey is ManagerGroupKey group
            ? _filteredGroups
                .FirstOrDefault(current => current.Key.Equals(group))
            : null;
    }

    // Повторное нажатие выбранного диапазона также запускает чтение.
    private void SelectScope(ManagerScopeViewModel scope) {
        if(!Scopes
               .Contains(scope)
           || !RefreshCommand.CanExecute(null)) {
            return;
        }

        SelectedScope = scope;
        RefreshCommand.Execute(null);
    }

    // Использует существующие флаги сессии и запроса, без второй машины состояний.
    private void NotifyPresentationState() {
        RaisePropertyChanged(nameof(CanChangeScope));
        RaisePropertyChanged(nameof(GeneralMessage));
        RaisePropertyChanged(nameof(HasGeneralMessage));
        if(IsBlocked || State.IsClosing) {
            DetailsDismissRequested?.Invoke();
        }
    }

    // Учитывает изменение отметок и операций только для строк результата.
    private void OnGroupStateChanged(ManagerGroupViewModel group, int previousSelected, int previousProcessing) {
        if(_updatingResults) {
            return;
        }

        _selectedCount += group.SelectedCount - previousSelected;
        SetProcessingCount(_processingCount + group.ProcessingCount - previousProcessing);
        RaisePropertyChanged(nameof(AreAllRowsChecked));
    }

    // Считает исходную выборку диапазона до применения статуса и поиска.
    private void UpdateResultCounts() {
        _fixedCount = _items.Values
            .Count(item => item.ResultStatus == ManagerElementStatus.Fixed);
        _warningCount = _items.Values
            .Count(item => item.ResultStatus == ManagerElementStatus.Warning);
        _correctCount = _items.Values
            .Count(item => item.ResultStatus == ManagerElementStatus.Correct);
        NotifyResultCounts();
    }

    // Обновляет тексты кнопок при смене диапазона или языка.
    private void NotifyResultCounts() {
        RaisePropertyChanged(nameof(AllResultsText));
        RaisePropertyChanged(nameof(FixedResultsText));
        RaisePropertyChanged(nameof(WarningResultsText));
        RaisePropertyChanged(nameof(CorrectResultsText));
    }

    // Форматирует подпись кнопки вместе с числом строк диапазона.
    private string FormatResultCount(string resource, int count) {
        return string.Format(CultureInfo.CurrentCulture, _localization.GetLocalizedString(resource), count);
    }

    // Переключает фильтр готовых строк без вызова обновления модели.
    private void SelectResultFilter(ManagerResultFilter filter) {
        if(filter == _resultFilter) {
            return;
        }

        _resultFilter = filter;
        RaisePropertyChanged(nameof(IsAllResultsFilter));
        RaisePropertyChanged(nameof(IsFixedResultsFilter));
        RaisePropertyChanged(nameof(IsWarningResultsFilter));
        RaisePropertyChanged(nameof(IsCorrectResultsFilter));
        RefreshFilteredRows();
    }

    // Сохраняет текущую позицию окна перед перепубликацией проекции поиска.
    private void RefreshFilteredRows() {
        ProjectionChanging?.Invoke(_projectionScope);
        ApplyResultFilters();
        ProjectionChanged?.Invoke(_projectionScope);
    }

    // Применяет статус до текстового фильтра и оставляет только группы с совпавшими строками.
    private void ApplyResultFilters() {
        string query = _searchText?.Trim();
        var groups = new List<ManagerGroupViewModel>(_groups.Count);
        _updatingResults = true;
        try {
            foreach(var group in _groups) {
                var matching = IsAllResultsFilter && string.IsNullOrEmpty(query)
                    ? group.Items
                    : group.Items
                        .Where(item => MatchesResultFilter(item) && MatchesSearch(item, query))
                        .ToList();
                group.SetFilteredItems(matching);
                if(group.Count > 0) {
                    groups.Add(group);
                }
            }
        } finally {
            _updatingResults = false;
        }

        var previousLastGroup = _filteredGroups
            .LastOrDefault();
        var lastGroup = groups
            .LastOrDefault();
        if(!ReferenceEquals(previousLastGroup, lastGroup)) {
            previousLastGroup?.SetLastVisibleGroup(false);
            lastGroup?.SetLastVisibleGroup(true);
        }

        _filteredGroups = groups.AsReadOnly();
        _filteredCount = groups
            .Sum(group => group.Count);
        UpdateSelectionSummary();
        UpdateVisibleRows(CreateVisibleRows());
        RaisePropertyChanged(nameof(GeneralMessage));
        RaisePropertyChanged(nameof(HasGeneralMessage));
        CommandManager.InvalidateRequerySuggested();
    }

    // Сопоставляет готовый статус строки с активной кнопкой.
    private bool MatchesResultFilter(ManagerItemViewModel item) {
        return _resultFilter switch {
            ManagerResultFilter.Fixed => item.ResultStatus == ManagerElementStatus.Fixed,
            ManagerResultFilter.Warning => item.ResultStatus == ManagerElementStatus.Warning,
            ManagerResultFilter.Correct => item.ResultStatus == ManagerElementStatus.Correct,
            _ => true
        };
    }

    // Ищет подстроку в тех же локализованных сведениях, которые показывают мини-окна.
    private bool MatchesSearch(ManagerItemViewModel item, string query) {
        if(string.IsNullOrEmpty(query)) {
            return true;
        }

        if(!_searchValues.TryGetValue(item, out string[] values)) {
            values = ManagerDetailsViewModel.GetSearchValues(item.Opening, _localization)
                .Concat(ManagerDetailsViewModel.GetSearchValues(item.Lintel, _localization))
                .ToArray();
            _searchValues.Add(item, values);
        }

        return values
            .Any(value => value?.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
    }

    // Одним действием меняет отметки результатов, включая детей свёрнутых групп.
    private void ToggleAllRows() {
        bool isChecked = AreAllRowsChecked != true;
        _updatingResults = true;
        try {
            foreach(var group in _filteredGroups) {
                group.IsChecked = isChecked;
            }
        } finally {
            _updatingResults = false;
            UpdateSelectionSummary();
        }
    }

    // Публикует один общий итог после фильтрации или массового выбора.
    private void UpdateSelectionSummary() {
        _selectedCount = _filteredGroups
            .Sum(group => group.SelectedCount);
        SetProcessingCount(
            _filteredGroups
                .Sum(group => group.ProcessingCount));
        RaisePropertyChanged(nameof(AreAllRowsChecked));
    }

    // Оповещает кнопку только после изменения агрегированного количества.
    private void SetProcessingCount(int count) {
        if(_processingCount == count) {
            return;
        }

        _processingCount = count;
        RaisePropertyChanged(nameof(ProcessText));
        CommandManager.InvalidateRequerySuggested();
    }

    // Собирает заголовки и только видимых детей в порядке текущего диапазона.
    private List<ManagerRowViewModel> CreateVisibleRows() {
        var rows = new List<ManagerRowViewModel>();
        foreach(var group in _filteredGroups) {
            rows.Add(group);
            if(group.IsExpanded) {
                rows.AddRange(group.FilteredItems);
            }
        }

        return rows;
    }

    // Передаёт небольшую дельту без Reset, а массовую замену публикует одним событием WPF.
    private void UpdateVisibleRows(IReadOnlyList<ManagerRowViewModel> rows) {
        var existingRows = new HashSet<ManagerRowViewModel>(_visibleRows);
        var targetRows = new HashSet<ManagerRowViewModel>(rows);
        int removed = _visibleRows
            .Count(row => !targetRows.Contains(row));
        int added = rows
            .Count(row => !existingRows.Contains(row));
        if(removed + added > PluginConfig.SystemPluginConfig.MaximumIncrementalChanges) {
            _visibleRows.ReplaceRows(rows);
            return;
        }

        for(int index = _visibleRows.Count - 1; index >= 0; index--) {
            if(!targetRows.Contains(_visibleRows[index])) {
                _visibleRows.RemoveAt(index);
            }
        }

        for(int index = 0; index < rows.Count; index++) {
            if(index < _visibleRows.Count
               && ReferenceEquals(_visibleRows[index], rows[index])) {
                continue;
            }

            if(existingRows.Contains(rows[index])) {
                _visibleRows.Move(_visibleRows.IndexOf(rows[index]), index);
            } else {
                _visibleRows.Insert(index, rows[index]);
            }
        }
    }

    // Лупа группы использует все ключи группы текущего диапазона.
    private static IEnumerable<ManagerItemKey> GetNavigationKeys(ManagerRowViewModel row) {
        var items = row is ManagerGroupViewModel group
            ? group.Items
            : new[] { (ManagerItemViewModel) row };
        return items
            .Select(item => item.Snapshot.Key)
            .Where(key => !string.IsNullOrEmpty(key.OpeningUniqueId) || !string.IsNullOrEmpty(key.LintelUniqueId));
    }

    // Передаёт только ключи снимков и сохраняет текущую проекцию после ответа Revit.
    private async Task NavigateAsync(ManagerRowViewModel row) {
        var request = new ManagerRequest(
            State.DocumentToken,
            State.Generation,
            navigationItems: GetNavigationKeys(row));
        SetNavigationState(true, null);
        Exception failure = null;
        try {
            await _requests.Enqueue(request).ConfigureAwait(false);
        } catch(Exception exception) when(exception is InvalidOperationException or OperationCanceledException) {
            failure = exception;
        } finally {
            await PublishRequestOutcomeAsync(() => {
                    string error = null;
                    if(failure is not null
                       && IsCurrentResponse(request.DocumentToken, request.Generation)) {
                        error = failure is OperationCanceledException
                            ? _localization.GetLocalizedString("Manager.NavigationFailed")
                            : failure.Message;
                    }

                    SetNavigationState(false, error);
                })
                .ConfigureAwait(false);
        }
    }

    // Обновляет доступность команд и сообщение без изменения строк.
    private void SetNavigationState(bool isNavigating, string error) {
        _isNavigating = isNavigating;
        _navigationError = error;
        RaisePropertyChanged(nameof(CanEditRows));
        NotifyPresentationState();
        CommandManager.InvalidateRequerySuggested();
    }

    // Передаёт в очередь диапазон и идентичность запроса, публикует независимый ответ на UI Dispatcher.
    private async Task RefreshContextAsync() {
        _navigationError = null;
        IsRefreshing = true;
        CommandManager.InvalidateRequerySuggested();
        var scope = SelectedScope.Scope;
        var request = new ManagerRequest(
            State.DocumentToken,
            State.AdvanceGeneration(),
            scope,
            _firstRead,
            _deletionCandidates);
        _firstRead = false;
        ManagerDocumentContext context = null;
        Exception failure = null;
        try {
            context = await _requests.Enqueue(request).ConfigureAwait(false);
        } catch(Exception exception) when(exception is InvalidOperationException or OperationCanceledException) {
            failure = exception;
        } finally {
            await PublishRequestOutcomeAsync(() => {
                    try {
                        if(context is not null) {
                            ApplyContext(context);
                        } else if(failure is not null
                                  && IsCurrentResponse(request.DocumentToken, request.Generation)) {
                            ApplyReadError(failure, scope);
                        }
                    } finally {
                        IsRefreshing = false;
                        CommandManager.InvalidateRequerySuggested();
                    }
                })
                .ConfigureAwait(false);
        }
    }

    // Завершает запрос на UI-потоке, пока окно и его сервисы принадлежат живой сессии.
    private async Task PublishRequestOutcomeAsync(Action publish) {
        if(_dispatcher.HasShutdownStarted) {
            return;
        }

        try {
            await _dispatcher.InvokeAsync(() => {
                    if(!_disposed
                       && !State.IsClosing) {
                        publish();
                    }
                })
                .Task.ConfigureAwait(false);
        } catch(OperationCanceledException) when(_dispatcher.HasShutdownStarted) {
            // Dispatcher уже завершает работу.
        }
    }

    // Показывает ошибку актуального запроса и сохраняет старые данные только для того же диапазона.
    private void ApplyReadError(Exception failure, ManagerScope scope) {
        DetailsDismissRequested?.Invoke();
        if(_projectionScope != scope) {
            SetItems(Array.Empty<ManagerItemViewModel>(), scope, true);
        }

        _readError = failure is OperationCanceledException
            ? _localization.GetLocalizedString("Manager.ReadFailed")
            : failure.Message;
    }

    // Отбрасывает результат, устаревший между завершением API и исполнением UI continuation.
    private void ApplyContext(ManagerDocumentContext context) {
        if(!IsCurrentResponse(context.DocumentToken, context.Generation)) {
            return;
        }

        foreach(var key in context.RemovedKeys) {
            _items.Remove(key);
            _hiddenState.Remove(key);
        }

        _deletionCandidates.Clear();
        var scope = context.ScopeStamp.Scope;
        if(SelectedScope.Scope != scope) {
            SelectedScope = Scopes.First(candidate => candidate.Scope == scope);
        }

        var items = context.AnalyzedRows
            .Select(CreateAnalyzedRow);
        bool retainUnseen = scope != ManagerScope.Project || context.Project.UnreadableCount > 0;
        SetItems(
            items
                .ToList(),
            scope,
            retainUnseen);
        _readError = null;
        _modelIsDirty = false;
        LastContext = context;
    }

    // Повторно использует представление, если диагностика, действия и сведения остались теми же.
    private ManagerItemViewModel CreateAnalyzedRow(ManagerAnalyzedRow row) {
        var snapshot = row.Snapshot;
        if(_processingIssues.Count > 0) {
            var issues = new[] { snapshot.Key.OpeningUniqueId, snapshot.Key.LintelUniqueId }
                .Where(id => id is not null && _processingIssues.ContainsKey(id))
                .Select(id => _processingIssues[id])
                .Distinct()
                .ToList();
            if(issues.Count > 0) {
                snapshot = new ManagerItemSnapshot(
                    snapshot.Key,
                    snapshot.GroupKey,
                    snapshot.Diagnostics
                        .Concat(issues),
                    snapshot.AllowedActions,
                    snapshot.DefaultAction,
                    snapshot.Corrections);
            }
        }

        if(!_items.TryGetValue(snapshot.Key, out var previous)) {
            return new ManagerItemViewModel(snapshot, row.Opening, row.Lintel, _localization);
        }

        if(previous.Snapshot == snapshot
           || (previous.Snapshot.GroupKey.Equals(snapshot.GroupKey)
               && previous.Snapshot.DefaultAction == snapshot.DefaultAction
               && previous.Snapshot.Corrections == snapshot.Corrections
               && previous.Snapshot.AllowedActions
                   .SequenceEqual(snapshot.AllowedActions)
               && SameDiagnostics(previous.Snapshot.Diagnostics, snapshot.Diagnostics)
               && SamePresentation(previous.Opening.Element, row.Opening)
               && SamePresentation(previous.Lintel.Element, row.Lintel))) {
            return previous;
        }

        return new ManagerItemViewModel(snapshot, row.Opening, row.Lintel, _localization);
    }

    // Сравнивает отображаемые поля и причины по текущим снимкам обеих сторон.
    private static bool SamePresentation(ManagerElementPresentation previous, ManagerElementPresentation current) {
        return current is null
            ? previous is null
            : previous is not null
              && previous.TypeName == current.TypeName
              && previous.Status == current.Status
              && previous.WidthMm == current.WidthMm
              && previous.HeightMm == current.HeightMm
              && previous.ThicknessMm == current.ThicknessMm
              && (previous.Information?.HasSameValues(current.Information) ?? current.Information is null)
              && SameDiagnostics(previous.Diagnostics, current.Diagnostics);
    }

    // Проверяет локализуемую диагностику по ключам и значениям аргументов.
    private static bool SameDiagnostics(
        IReadOnlyList<ManagerDiagnostic> previous,
        IReadOnlyList<ManagerDiagnostic> current) {
        if(previous.Count != current.Count) {
            return false;
        }

        for(int i = 0; i < previous.Count; i++) {
            if(previous[i].LocalizationKey != current[i].LocalizationKey
               || previous[i].IsInformational != current[i].IsInformational
               || !previous[i]
                   .Arguments
                   .SequenceEqual(current[i].Arguments)) {
                return false;
            }
        }

        return true;
    }

    // Сообщает о неполной выборке или о подтверждённом отсутствии подходящих экземпляров.
    private string GetProjectMessage() {
        var project = LastContext?.Project;
        if(project is null) {
            return null;
        }

        if(project.UnreadableCount > 0) {
            return string.Format(
                CultureInfo.CurrentCulture,
                _localization.GetLocalizedString("Manager.ReadPartial"),
                project.UnreadableCount);
        }

        if(project.Matches.Count > 0) {
            return null;
        }

        bool isScoped = LastContext.ScopeStamp?.Scope is ManagerScope.View or ManagerScope.Selected;
        return _localization.GetLocalizedString(
            isScoped
                ? "Manager.ScopeEmpty"
                : "Manager.ProjectEmpty");
    }

    // Добавляет явное предупреждение, только если показана предыдущая выборка.
    private string GetReadErrorMessage() {
        return _groups.Count > 0
            ? _readError + " " + _localization.GetLocalizedString("Manager.PreviousData")
            : _readError;
    }

    // Проверяет актуальность успешного ответа и ошибки в момент их применения на UI-потоке.
    private bool IsCurrentResponse(Guid documentToken, long generation) {
        return !State.IsClosing
               && !State.IsBlocked
               && documentToken == State.DocumentToken
               && generation == State.Generation;
    }
}

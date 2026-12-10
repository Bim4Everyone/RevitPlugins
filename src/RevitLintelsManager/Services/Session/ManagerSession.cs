using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI.Events;

using dosymep;
using dosymep.Revit;
using dosymep.SimpleServices;

using Ninject;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Services.Navigation;
using RevitLintelsManager.Services.Processing;
using RevitLintelsManager.Services.Project;
using RevitLintelsManager.Services.Revit;
using RevitLintelsManager.ViewModels;
using RevitLintelsManager.Views;

namespace RevitLintelsManager.Services.Session;

/// <summary>Владелец окна и контейнера; API доступен только команде и callbacks Revit.</summary>
internal sealed class ManagerSession(
    RevitRepository repository,
    IManagerScopeReader scopeReader,
    IProjectSnapshotReader snapshots,
    IManagerViewService views,
    ManagerWindow window,
    ManagerViewModel viewModel,
    WindowPlatformEvents platformEvents,
    ILoggerService logger,
    ILocalizationService localization,
    IManagerRequestDispatcher requests,
    IManagerProcessingService processing,
    IProgressDialogFactory progressFactory) : IManagerSession {
    private CancellationTokenSource _batchCancellation;
    private bool _checkViewMembership;
    private int? _closingDocumentId;

    private IKernel _kernel;
    private long? _observedGeneration;
    private ManagerScopeStamp _observedScope;
    private ProjectReadCache _readTracking;
    private bool _refreshAfterReturn;
    private bool _releaseScheduled;
    private long? _returnRefreshGeneration;
    private bool _started;
    private ManagerDocumentContext _startupSelectionContext;
    private bool _subscribed;
    private bool _windowClosed;

    public event Action Released;

    /// <inheritdoc />
    public void Start(IKernel kernel, Action<Exception> reportStartupFailure) {
        if(_started) {
            throw new InvalidOperationException(localization.GetLocalizedString("Manager.SessionAlreadyStarted"));
        }

        _started = true;
        AppDomain.CurrentDomain.AssemblyResolve += ResolveSessionAssembly;
        try {
            _subscribed = true;
            _readTracking = snapshots.TrackDocumentChanges(viewModel.State.Config);
            repository.UIApplication.Idling += OnIdling;
            repository.UIApplication.ViewActivated += OnViewActivated;
            repository.Application.DocumentClosing += OnDocumentClosing;
            repository.Application.DocumentClosed += OnDocumentClosed;
            _readTracking.Changed += OnDocumentChanged;
            repository.UIApplication.ApplicationClosing += OnApplicationClosing;
            window.Closed += OnWindowClosed;
            window.Closing += OnWindowClosing;
            viewModel.CloseRequested += RequestClose;
            viewModel.ProcessingRequested += ProcessAsync;
            UpdateDocumentState();
            requests.StartAcceptingRequests();
            _kernel = kernel;
            window.Dispatcher.InvokeAsync(() => ShowWindowAsync(reportStartupFailure));
        } catch {
            _kernel = null;
            try {
                requests.BeginClose();
                requests.TryDisposeInApiContext();
                Unsubscribe();
                ReleaseWindow();
            } finally {
                try {
                    platformEvents.Dispose();
                } finally {
                    AppDomain.CurrentDomain.AssemblyResolve -= ResolveSessionAssembly;
                }
            }

            throw;
        }
    }

    /// <inheritdoc />
    public void Activate() {
        if(viewModel.State.IsClosing) {
            FinishInApiContext();
            return;
        }

        UpdateDocumentState();
        if(!window.IsVisible
           || _batchCancellation is not null) {
            return;
        }

        if(window.WindowState == WindowState.Minimized) {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
    }

    /// <inheritdoc />
    public async Task<ProcessingBatchResult> ProcessAsync(ProcessingPlan plan) {
        if(plan is null
           || plan.Operations.Count == 0
           || !viewModel.CanEditRows
           || _batchCancellation is not null) {
            return null;
        }

        using var cancellation = new CancellationTokenSource();
        _batchCancellation = cancellation;
        bool locked = false;
        try {
            viewModel.SetProcessing(true);
            var approved = processing.Confirm(plan);
            if(approved is null
               || viewModel.State.IsClosing
               || viewModel.State.IsBlocked) {
                return null;
            }

            var scope = viewModel.LastContext?.ScopeStamp?.Scope ?? viewModel.SelectedScope.Scope;
            using var dialog = progressFactory.CreateDialog();
            dialog.MaxValue = plan.Operations.Count;
            dialog.DisplayTitleFormat = localization.GetLocalizedString("Processing.Progress");
            var progress = new BatchProgress(dialog.CreateProgress());
            using var registration = dialog.CreateCancellationToken().Register(cancellation.Cancel);
            locked = window.IsEnabled;
            if(locked) {
                window.SetBatchInputEnabled(false);
            }

            dialog.Show();
            progress.Report(0);
            if(cancellation.IsCancellationRequested
               || viewModel.State.IsBlocked
               || viewModel.State.IsClosing
               || plan.Generation != viewModel.State.Generation) {
                return new ProcessingBatchResult(ProcessingStatus.Canceled, []);
            }

            return await requests.EnqueueBatch(approved, scope, cancellation.Token, progress);
        } catch(OperationCanceledException) when(cancellation.IsCancellationRequested) {
            return new ProcessingBatchResult(ProcessingStatus.Canceled, []);
        } finally {
            _batchCancellation = null;
            viewModel.SetProcessing(false);
            if(locked && !viewModel.State.IsClosing) {
                window.SetBatchInputEnabled(true);
            }
        }
    }

    /// <inheritdoc />
    public void RequestClose() {
        _batchCancellation?.Cancel();
        if(viewModel.State.IsClosing) {
            return;
        }

        viewModel.State.IsClosing = true;
        viewModel.State.NavigationStamp = null;
        viewModel.State.AdvanceGeneration();
        requests.BeginClose();
        viewModel.SetBlocked(true);
    }

    // Показывает окно после завершения первого запроса, если исходная сессия ещё открыта.
    private async Task ShowWindowAsync(Action<Exception> reportStartupFailure) {
        try {
            if(viewModel.State.IsClosing) {
                return;
            }

            await viewModel.LoadInitialContextAsync();
            if(!viewModel.State.IsClosing) {
                if(viewModel.LastContext is { ScopeStamp.Scope: ManagerScope.Selected } context) {
                    _startupSelectionContext = context;
                }

                window.Show();
            }
        } catch(Exception exception) {
            if(viewModel.State.IsClosing) {
                return;
            }

            try {
                reportStartupFailure(exception);
            } finally {
                RequestClose();
            }
        }
    }

    // Оставляет окно живым до безопасного возврата pending/active обработчика.
    private void OnWindowClosing(object sender, CancelEventArgs e) {
        e.Cancel = true;
        if(_batchCancellation is null) {
            RequestClose();
        }
    }

    // Запоминает закрытие без обращения к Revit API из WPF.
    private void OnWindowClosed(object sender, EventArgs e) {
        _windowClosed = true;
        RequestClose();
    }

    // Проверяет документ и завершает отложенное освобождение в разрешённом контексте.
    private void OnIdling(object sender, IdlingEventArgs e) {
        if(viewModel.State.IsClosing
           || !repository.Document.IsValidObject) {
            FinishInApiContext();
            if(!_releaseScheduled) {
                e.SetRaiseWithoutDelay();
            }

            return;
        }

        UpdateDocumentState(true);
        requests.PumpInApiContext();
        RestoreStartupSelection();
        RefreshChangedScope();
    }

    // Блокирует окно сразу после смены активного документа.
    private void OnViewActivated(object sender, ViewActivatedEventArgs e) {
        UpdateDocumentState();
    }

    // Блокирует сессию до подтверждения закрытия исходного документа.
    private void OnDocumentClosing(object sender, DocumentClosingEventArgs e) {
        if(!viewModel.State.IsClosing
           && repository.Document.IsValidObject
           && repository.Document.Equals(e.Document)) {
            _closingDocumentId = e.DocumentId;
            SetDocumentBlocked(true);
        }
    }

    // Сверяет парное событие по ID закрытия. При отмене исходный документ сверяется на Idling.
    private void OnDocumentClosed(object sender, DocumentClosedEventArgs e) {
        if(e.DocumentId != _closingDocumentId) {
            return;
        }

        _closingDocumentId = null;
        if(e.Status == RevitAPIEventStatus.Succeeded) {
            FinishInApiContext();
        }
    }

    // Инвалидирует снимок исходного документа без автоматического чтения после правки или Undo.
    private void OnDocumentChanged(DocumentChangedEventArgs e, bool affectsAnalysis) {
        if(viewModel.State.IsClosing) {
            return;
        }

        if(e is not null
           && requests.IsPreparingManagerView) {
            var transactions = e.GetTransactionNames();
            if(transactions.Count == 1
               && views.IsViewTransaction(
                   transactions
                       .Single())) {
                return;
            }
        }

        if(!affectsAnalysis) {
            if(viewModel.SelectedScope.Scope == ManagerScope.View
               && repository.IsSourceDocumentActive(repository.UIApplication)) {
                var activeView = repository.ActiveUIDocument.ActiveView;
                _checkViewMembership |= e.GetModifiedElementIds()
                    .Concat(e.GetAddedElementIds())
                    .Any(id => id == activeView.Id
                               || repository.Document.GetElement(id)?.Category?.GetBuiltInCategory()
                               == BuiltInCategory.OST_SectionBox);
            }

            return;
        }

        if(viewModel.IsRefreshing
           && viewModel.LastContext?.ScopeStamp is { } acceptedScope
           && _observedScope?.Scope == acceptedScope.Scope) {
            // Позволяет Idling снова заметить смену источника, если её запрос ещё не применён.
            _observedScope = acceptedScope;
        }

        if(viewModel.IsRefreshing
           && _returnRefreshGeneration == viewModel.State.Generation
           && viewModel.LastContext?.Generation != _returnRefreshGeneration) {
            _refreshAfterReturn = true;
        }

        viewModel.State.AdvanceGeneration();
        requests.InvalidateRequests();
        IEnumerable<ElementId> deleted = e?.GetDeletedElementIds() ?? [];
        viewModel.InvalidateModel(
            deleted
                .Select(id => (long) id.GetIdValue()));
    }

    // Завершает сессию при выходе из приложения.
    private void OnApplicationClosing(object sender, ApplicationClosingEventArgs e) {
        FinishInApiContext(true);
    }

    // Блокирует сразу, а возобновляет запросы на Idling после завершения отменённого UI-запроса.
    private void UpdateDocumentState(bool resume = false) {
        if(viewModel.State.IsClosing
           || _closingDocumentId.HasValue) {
            return;
        }

        if(!repository.IsSourceDocumentActive(repository.UIApplication)) {
            SetDocumentBlocked(true);
        } else if(resume && !viewModel.IsBusy) {
            SetDocumentBlocked(false);
        }
    }

    // Смена доступности документа инвалидирует задачи и ещё не опубликованные UI-ответы.
    private void SetDocumentBlocked(bool isBlocked) {
        if(viewModel.State.IsBlocked != isBlocked) {
            if(isBlocked) {
                _batchCancellation?.Cancel();
            }

            viewModel.State.NavigationStamp = null;
            viewModel.State.AdvanceGeneration();
            requests.InvalidateRequests();
            _refreshAfterReturn = !isBlocked;
            _returnRefreshGeneration = null;
        }

        viewModel.SetBlocked(isBlocked);
    }

    // Восстанавливает потерянное выделение один раз после показа окна, до проверки изменений диапазона.
    private void RestoreStartupSelection() {
        if(!window.IsVisible || _startupSelectionContext is not { } startup) {
            return;
        }

        _startupSelectionContext = null;
        if(viewModel.State.IsBlocked || startup.Generation != viewModel.State.Generation) {
            return;
        }

        try {
            repository.RestoreStartupSelection(startup.ScopeStamp);
        } catch(Exception exception) when(RevitElementRead.IsElementReadException(exception)) {
            logger.Warning(exception, localization.GetLocalizedString("Manager.StartupSelectionRestoreFailed"));
        }
    }

    // Сравнивает источник текущего диапазона на Idling и ставит изменившийся диапазон в существующую очередь.
    private void RefreshChangedScope() {
        if(!window.IsVisible
           || !viewModel.RefreshCommand.CanExecute(null)) {
            return;
        }

        var context = viewModel.LastContext;
        if(context is not null
           && _observedGeneration != context.Generation) {
            _observedGeneration = context.Generation;
            _observedScope = context.ScopeStamp;
        }

        var scope = viewModel.SelectedScope.Scope;
        bool visibilityChanged = _checkViewMembership
                                 && scope == ManagerScope.View
                                 && scopeReader.HasViewMembershipChanged(context, viewModel.State.Config);
        _checkViewMembership = false;
        var navigation = viewModel.State.NavigationStamp;
        viewModel.State.NavigationStamp = null;
        if(!_refreshAfterReturn
           && (_observedScope is null || scope == ManagerScope.Project)) {
            return;
        }

        var currentScope = scopeReader.CaptureScopeStamp(scope);
        bool sourceChanged = _observedScope?.Scope == scope && !_observedScope.Matches(currentScope);
        bool ownNavigation = navigation?.Matches(viewModel.State, currentScope) == true;
        _observedScope = currentScope;
        if(_refreshAfterReturn
           || visibilityChanged
           || (sourceChanged && !ownNavigation)) {
            bool isReturnRefresh = _refreshAfterReturn;
            _refreshAfterReturn = false;
            viewModel.RefreshCommand.Execute(null);
            _returnRefreshGeneration = isReturnRefresh
                ? viewModel.State.Generation
                : null;
        }
    }

    // Снимает API-подписки до выхода из callback, а контейнер освобождает после его возврата.
    private void FinishInApiContext(bool releaseImmediately = false) {
        if(_releaseScheduled) {
            if(releaseImmediately) {
                ReleaseResources();
            }

            return;
        }

        RequestClose();
        if(_batchCancellation is not null) {
            requests.PumpInApiContext();
            return;
        }

        if(!requests.TryDisposeInApiContext()) {
            return;
        }

        _releaseScheduled = true;
        try {
            Unsubscribe();
        } finally {
            if(releaseImmediately || window.Dispatcher.HasShutdownStarted) {
                ReleaseResources();
            } else {
                window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(ReleaseResources));
            }
        }
    }

    // Удаляет подписки, созданные в исходном API-контексте.
    private void Unsubscribe() {
        if(!_subscribed) {
            return;
        }

        _subscribed = false;
        if(_readTracking is not null) {
            _readTracking.Changed -= OnDocumentChanged;
            _readTracking.Dispose();
        }

        _readTracking = null;
        repository.UIApplication.Idling -= OnIdling;
        repository.UIApplication.ViewActivated -= OnViewActivated;
        repository.Application.DocumentClosing -= OnDocumentClosing;
        repository.Application.DocumentClosed -= OnDocumentClosed;
        repository.UIApplication.ApplicationClosing -= OnApplicationClosing;
        window.Closed -= OnWindowClosed;
        window.Closing -= OnWindowClosing;
        viewModel.CloseRequested -= RequestClose;
        viewModel.ProcessingRequested -= ProcessAsync;
    }

    // Освобождает только WPF и управляемые ресурсы, без чтения Document.
    private void ReleaseResources() {
        var kernel = _kernel;
        if(kernel is null) {
            return;
        }

        _kernel = null;
        try {
            ReleaseResource(ReleaseWindow, "Manager.WindowReleaseFailed");
        } finally {
            try {
                ReleaseResource(platformEvents.Dispose, "Manager.PlatformEventsReleaseFailed");
            } finally {
                try {
                    ReleaseResource(kernel.Dispose, "Manager.ContainerReleaseFailed");
                } finally {
                    AppDomain.CurrentDomain.AssemblyResolve -= ResolveSessionAssembly;
                    var released = Released;
                    Released = null;
                    released?.Invoke();
                }
            }
        }
    }

    // Отсоединяет данные окна даже при ошибке его закрытия.
    private void ReleaseWindow() {
        try {
            if(!_windowClosed) {
                window.Close();
                _windowClosed = true;
            }
        } finally {
            window.DataContext = null;
        }
    }

    // Записывает ошибку конкретного ресурса, оставляя остальной порядок освобождения действующим.
    private void ReleaseResource(Action release, string errorKey) {
        string message = localization.GetLocalizedString(errorKey);
        try {
            release();
        } catch(Exception exception) {
            logger.Warning(exception, message);
        }
    }

    // Продлевает существующий корпоративный механизм разрешения DLL до завершения сессии.
    private Assembly ResolveSessionAssembly(object sender, ResolveEventArgs args) {
        return AppDomainExtensions.CurrentDomain_AssemblyResolve(sender, args);
    }
}

using System;
using System.Threading;
using System.Threading.Tasks;

using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

using dosymep.SimpleServices;

using RevitClashDetective.Models;

namespace RevitClashDetective.Services;

internal sealed class ModelessRevitOperations : IModelessRevitOperations, IDisposable {
    private readonly Func<bool> _isDocumentContextValid;
    private readonly Action<Action> _raise;
    private readonly Action _dispose;
    private readonly string _documentUnavailableMessage;
    private readonly string _operationPendingMessage;
    private PendingOperation _pending;
    private int _disposed;

    public ModelessRevitOperations(
        UIApplication uiApplication,
        RevitRepository revitRepository,
        ILocalizationService localizationService = null) {
        if(uiApplication is null) {
            throw new ArgumentNullException(nameof(uiApplication));
        }
        if(revitRepository is null) {
            throw new ArgumentNullException(nameof(revitRepository));
        }

        _documentUnavailableMessage = localizationService?.GetLocalizedString(
            "ChecksPage.Error.DocumentUnavailable")
            ?? "The operation document is closed or is no longer active.";
        _operationPendingMessage = localizationService?.GetLocalizedString(
            "ChecksPage.Error.OperationPending")
            ?? "Another Revit operation is already queued or running.";
        Document document = revitRepository.Doc
            ?? throw new InvalidOperationException(_documentUnavailableMessage);
        var handler = new ExternalEventHandler();
        ExternalEvent externalEvent = ExternalEvent.Create(handler);
        _isDocumentContextValid = () => IsDocumentContextValid(uiApplication, document);
        _raise = callback => {
            handler.Callback = callback;
            externalEvent.Raise();
        };
        _dispose = () => {
            handler.Callback = null;
            externalEvent.Dispose();
        };
    }

    internal ModelessRevitOperations(
        Func<bool> isDocumentContextValid,
        Action<Action> raise,
        Action dispose) {
        _isDocumentContextValid = isDocumentContextValid
            ?? throw new ArgumentNullException(nameof(isDocumentContextValid));
        _raise = raise ?? throw new ArgumentNullException(nameof(raise));
        _dispose = dispose ?? throw new ArgumentNullException(nameof(dispose));
        _documentUnavailableMessage = "The operation document is closed or is no longer active.";
        _operationPendingMessage = "Another Revit operation is already queued or running.";
    }

    public bool IsBusy => Volatile.Read(ref _pending) is not null;

    public bool IsDisposed => _disposed != 0;

    public async Task<TResult> RunAsync<TResult>(
        Func<TResult> operation,
        CancellationToken cancellationToken) {
        if(operation is null) {
            throw new ArgumentNullException(nameof(operation));
        }
        if(_disposed != 0) {
            throw new ObjectDisposedException(nameof(ModelessRevitOperations));
        }
        cancellationToken.ThrowIfCancellationRequested();

        var pending = new PendingOperation(() => operation(), cancellationToken);
        if(Interlocked.CompareExchange(ref _pending, pending, null) is not null) {
            pending.Dispose();
            throw new InvalidOperationException(_operationPendingMessage);
        }

        try {
            _raise(() => Execute(pending));
        } catch(Exception ex) {
            if(Interlocked.CompareExchange(ref _pending, null, pending) == pending) {
                pending.SetException(ex);
            }
            pending.Dispose();
            throw;
        }

        return (TResult) await pending.Task.ConfigureAwait(false);
    }

    public void Dispose() {
        if(Interlocked.Exchange(ref _disposed, 1) != 0) {
            return;
        }

        PendingOperation pending = Interlocked.Exchange(ref _pending, null);
        pending?.SetCanceled();
        pending?.Dispose();
        _dispose();
    }

    private void Execute(PendingOperation pending) {
        if(!ReferenceEquals(Interlocked.CompareExchange(ref _pending, pending, pending), pending)) {
            return;
        }

        try {
            if(pending.CancellationToken.IsCancellationRequested) {
                pending.SetCanceled();
            } else if(!_isDocumentContextValid()) {
                pending.SetException(new InvalidOperationException(_documentUnavailableMessage));
            } else {
                pending.SetResult();
            }
        } catch(Exception ex) {
            pending.SetException(ex);
        } finally {
            Interlocked.CompareExchange(ref _pending, null, pending);
            pending.Dispose();
        }
    }

    private static bool IsDocumentContextValid(UIApplication uiApplication, Document document) {
        try {
            return document.IsValidObject
                && ReferenceEquals(uiApplication.ActiveUIDocument?.Document, document);
        } catch(AccessViolationException) {
            return false;
        } catch(Autodesk.Revit.Exceptions.InvalidOperationException) {
            return false;
        }
    }

    private sealed class ExternalEventHandler : IExternalEventHandler {
        public Action Callback { get; set; }

        public void Execute(UIApplication app) {
            Action callback = Callback;
            Callback = null;
            callback?.Invoke();
        }

        public string GetName() {
            return nameof(RevitClashDetective);
        }
    }

    private sealed class PendingOperation : IDisposable {
        private readonly Func<object> _operation;
        private readonly TaskCompletionSource<object> _completion;
        private CancellationTokenRegistration _registration;

        public PendingOperation(Func<object> operation, CancellationToken cancellationToken) {
            _operation = operation ?? throw new ArgumentNullException(nameof(operation));
            CancellationToken = cancellationToken;
            _completion = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            _registration = cancellationToken.Register(Cancel);
        }

        public CancellationToken CancellationToken { get; }
        public Task<object> Task => _completion.Task;

        public void SetResult() {
            CancellationToken.ThrowIfCancellationRequested();
            _completion.TrySetResult(_operation());
        }

        public void SetException(Exception exception) {
            _completion.TrySetException(exception);
        }

        public void SetCanceled() {
            _completion.TrySetCanceled(CancellationToken);
        }

        public void Dispose() {
            _registration.Dispose();
        }

        private void Cancel() {
            SetCanceled();
        }
    }
}

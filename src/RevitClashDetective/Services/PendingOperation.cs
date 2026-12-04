using System;
using System.Threading;
using System.Threading.Tasks;

namespace RevitClashDetective.Services;

internal sealed class PendingOperation : IDisposable {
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

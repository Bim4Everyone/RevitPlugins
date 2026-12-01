using System;
using System.Threading;
using System.Threading.Tasks;

namespace RevitClashDetective.Services;

internal interface IModelessRevitOperations {
    bool IsBusy { get; }
    bool IsDisposed { get; }
    Task<TResult> RunAsync<TResult>(Func<TResult> operation, CancellationToken cancellationToken);
}

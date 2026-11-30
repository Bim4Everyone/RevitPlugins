using System;
using System.Threading;
using System.Threading.Tasks;

namespace RevitClashDetective.Services;

internal interface IModelessRevitOperations {
    bool IsBusy { get; }
    Task<TResult> RunAsync<TResult>(Func<TResult> operation, CancellationToken cancellationToken);
}

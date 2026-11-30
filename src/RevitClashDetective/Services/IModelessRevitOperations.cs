using System;
using System.Threading;
using System.Threading.Tasks;

namespace RevitClashDetective.Services;

internal interface IModelessRevitOperations {
    Task<TResult> RunAsync<TResult>(Func<TResult> operation, CancellationToken cancellationToken);
}

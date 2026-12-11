using System;
using System.Threading;
using System.Threading.Tasks;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;

namespace RevitLintelsManager.Services.Session;

/// <summary>Пакет остаётся у очереди до выхода из обработчика и завершения pending failures.</summary>
internal sealed class PendingBatch(
    ApprovedProcessingPlan approved,
    ManagerScope scope,
    IProgress<int> progress,
    CancellationToken token) {
    public ApprovedProcessingPlan Approved { get; } = approved;
    public ManagerScope Scope { get; } = scope;
    public IProgress<int> Progress { get; } = progress;
    public CancellationTokenSource Cancellation { get; } = CancellationTokenSource.CreateLinkedTokenSource(token);

    public TaskCompletionSource<ProcessingBatchResult> Completion { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ProcessingBatchResult Result { get; set; }
    public Exception Error { get; set; }
    public bool Returned { get; set; }
}

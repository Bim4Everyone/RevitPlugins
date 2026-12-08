using System.Threading.Tasks;

using RevitLintelsManager.Models;

namespace RevitLintelsManager.Services;

/// <summary>Запрос и однократно завершаемый результат.</summary>
internal sealed class PendingRequest(ManagerRequest request) {
    public ManagerRequest Request { get; } = request;
    public TaskCompletionSource<ManagerDocumentContext> Completion { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}

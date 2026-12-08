using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Фактический исход локальной операции и сообщения, пригодные после выхода из Revit.</summary>
internal sealed class ProcessingResult(ProcessingOperation operation, ProcessingStatus status,
    IEnumerable<string> diagnostics, string installedLintelUniqueId = null, string userMessage = null) {
    public ProcessingOperation Operation { get; } = operation;
    public ProcessingStatus Status { get; } = status;
    public string InstalledLintelUniqueId { get; } = installedLintelUniqueId;

    /// <summary>Ключ сохранённого проёма и нового экземпляра после успешного commit установки или замены.</summary>
    public ManagerItemKey? InstalledPairKey => InstalledLintelUniqueId is null ? null
        : new ManagerItemKey(Operation.Key.DocumentToken, Operation.Key.OpeningUniqueId, InstalledLintelUniqueId);
    public IReadOnlyList<string> Diagnostics { get; } = diagnostics.ToList().AsReadOnly();
    public string UserMessage => userMessage ?? Diagnostics.FirstOrDefault();
    public bool MustStop => Status is ProcessingStatus.Pending or ProcessingStatus.Fatal or ProcessingStatus.Canceled;
}

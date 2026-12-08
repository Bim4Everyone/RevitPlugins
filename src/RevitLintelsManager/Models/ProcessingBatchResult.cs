using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Результаты начатых операций после проверки исхода всей группы.</summary>
internal sealed class ProcessingBatchResult(ProcessingStatus status, IEnumerable<ProcessingResult> operations) {

    public ProcessingStatus Status { get; } = status;
    public IReadOnlyList<ProcessingResult> Operations { get; } = operations
        .ToList()
        .AsReadOnly();
}

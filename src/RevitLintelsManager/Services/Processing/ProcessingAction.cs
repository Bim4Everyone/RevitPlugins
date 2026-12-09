using System;
using System.Threading;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Services.Processing;

/// <summary>Изменение одной строки и проверка результата после регенерации.</summary>
internal sealed class ProcessingAction(
    ManagerAction action,
    Action<ProcessingTarget, CancellationToken> apply,
    Action<ProcessingTarget> verify) {
    public bool ChangesFixation { get; } = action is ManagerAction.SetFixation or ManagerAction.ClearFixation;

    public Action<ProcessingTarget, CancellationToken> Apply { get; } =
        apply ?? throw new ArgumentNullException(nameof(apply));

    public Action<ProcessingTarget> Verify { get; } = verify ?? throw new ArgumentNullException(nameof(verify));
}

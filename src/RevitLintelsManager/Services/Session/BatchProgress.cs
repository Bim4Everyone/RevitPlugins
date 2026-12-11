using System;

namespace RevitLintelsManager.Services.Session;

/// <summary>Передаёт число обработанных строк в окно, которое принимает индекс с нуля.</summary>
internal sealed class BatchProgress(IProgress<int> dialogProgress) : IProgress<int> {
    /// <inheritdoc />
    public void Report(int completed) {
        dialogProgress.Report(completed - 1);
    }
}

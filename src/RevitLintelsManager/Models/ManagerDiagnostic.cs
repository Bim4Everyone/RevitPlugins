using System.Collections.Generic;
using System.Linq;

namespace RevitLintelsManager.Models;

/// <summary>Локализуемая диагностическая причина без объектов API.</summary>
internal sealed class ManagerDiagnostic(
    string localizationKey,
    IEnumerable<string> arguments,
    bool isInformational = false) {
    public string LocalizationKey { get; } = localizationKey;

    public IReadOnlyList<string> Arguments { get; } = arguments
        .ToList()
        .AsReadOnly();

    public bool IsInformational { get; } = isInformational;
}

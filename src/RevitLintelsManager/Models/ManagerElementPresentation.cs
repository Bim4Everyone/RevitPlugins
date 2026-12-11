using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Независимые сведения элемента, необходимые для отображения строки.</summary>
internal sealed class ManagerElementPresentation(
    string typeName,
    ManagerElementStatus status,
    ManagerElementInfo information = null,
    IEnumerable<ManagerDiagnostic> diagnostics = null,
    double? widthMm = null,
    double? heightMm = null,
    double? thicknessMm = null) {
    public string TypeName { get; } = typeName;
    public ManagerElementStatus Status { get; } = status;
    public ManagerElementInfo Information { get; } = information;
    public double? WidthMm { get; } = widthMm;
    public double? HeightMm { get; } = heightMm;
    public double? ThicknessMm { get; } = thicknessMm;

    public IReadOnlyList<ManagerDiagnostic> Diagnostics { get; } =
        (diagnostics ?? Enumerable.Empty<ManagerDiagnostic>())
        .ToList()
        .AsReadOnly();
}

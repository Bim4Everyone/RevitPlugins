namespace RevitSpatialDiagnostics.Models;

/// <summary>Вид дефекта определяет цель приближения независимо от языка интерфейса.</summary>
internal enum ContourIssueKind {
    Gap,
    Crossing,
    Overlap
}

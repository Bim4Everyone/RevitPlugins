using System.Windows;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Контрольная точка, пара концов или точный участок совпадения с обеими исходными ветвями.</summary>
internal sealed class ContourFinding(
    ContourIssueKind kind,
    BoundaryPart first,
    BoundaryPart second,
    BoundaryPart target) {
    public ContourIssueKind Kind { get; } = kind;
    public BoundaryPart First { get; } = first;
    public BoundaryPart Second { get; } = second;
    public BoundaryPart Target { get; } = target;
    public Point Marker => Target.At(0.5);
}

using System.Collections.Generic;
using System.Globalization;
using System.Windows;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Снимок находки без привязок к окну, документу и объектам API.</summary>
internal sealed class PlanMarker {
    /// <summary>Вычисляет точки показа один раз при смене результата.</summary>
    public PlanMarker(ContourFinding finding, int number, bool selected) {
        Kind = finding.Kind;
        Center = finding.Marker;
        Target = finding.Target.Draw();
        Number = number.ToString(CultureInfo.InvariantCulture);
        Selected = selected;
        if(Kind == ContourIssueKind.Crossing) {
            First = finding.First.Draw();
            Second = finding.Second.Draw();
        }
    }

    public ContourIssueKind Kind { get; }
    public Point Center { get; }
    public string Number { get; }
    public bool Selected { get; }
    public IReadOnlyList<Point> Target { get; }
    public IReadOnlyList<Point> First { get; } = [];
    public IReadOnlyList<Point> Second { get; } = [];
}

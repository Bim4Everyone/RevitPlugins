using System.Windows.Media;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Палитра нативной геометрии DirectContext3D.</summary>
internal static class PlanColors {
    /// <summary>Возвращает непрозрачный цвет слоя в обоих режимах отображения.</summary>
    public static Color GetColor(PlanInk ink) {
        return ink switch {
            PlanInk.Boundary => Color.FromRgb(0, 170, 241),
            PlanInk.Highlight => Color.FromRgb(255, 69, 0),
            PlanInk.Joint => Color.FromRgb(220, 20, 60),
            PlanInk.Start => Color.FromRgb(255, 140, 0),
            PlanInk.End => Color.FromRgb(255, 215, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(ink))
        };
    }
}

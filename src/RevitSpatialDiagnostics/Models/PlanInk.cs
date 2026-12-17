namespace RevitSpatialDiagnostics.Models;

/// <summary>Цвет и порядок отрисовки слоёв от контура к концам разрыва.</summary>
internal enum PlanInk {
    Boundary,
    Highlight,
    Joint,
    Start,
    End
}

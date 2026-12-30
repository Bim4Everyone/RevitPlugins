namespace RevitSpatialDiagnostics.Models;

/// <summary>Выбор без зума, показ с диагностикой, открытие вида или только приближение координат.</summary>
internal enum PlanAction {
    Select,
    Zoom,
    Open,
    Locate
}

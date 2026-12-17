using System.Collections.Generic;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Результаты одного чтения документа, не содержащие объектов Revit.</summary>
internal sealed class DiagnosticsSnapshot(IReadOnlyList<SpatialItem> rooms) {
    public IReadOnlyList<SpatialItem> Rooms { get; } = rooms;
    public IReadOnlyList<SpatialItem> Areas { get; set; } = [];
}

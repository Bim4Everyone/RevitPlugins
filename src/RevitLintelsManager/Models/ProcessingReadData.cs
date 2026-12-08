using System.Collections.Generic;

using RevitLintelsManager.Services.Revit;

namespace RevitLintelsManager.Models;

/// <summary>Данные одного чтения диапазона для последующей записи без хранения объектов Revit.</summary>
internal sealed class ProcessingReadData {

    public LintelFamilyFacts LintelFamily { get; set; }
    public Dictionary<string, (string Name, double Offset)> OpeningPlanes { get; } = [];
    public string AlignmentViewId { get; set; }
    public LintelAnnotationIndex Annotations { get; set; }
    public IReadOnlyList<EndWallSnapshot> EndWalls { get; set; } = [];
    public IReadOnlyList<ManagerOpeningSnapshot> MatchOpenings { get; set; }
    public IReadOnlyList<ManagerLintelSnapshot> MatchLintels { get; set; }
    public MatchColumns<ManagerOpeningSnapshot> OpeningCenters { get; set; }
    public Dictionary<string, GeometryBounds> MatchHostBounds { get; } = [];
}

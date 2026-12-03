using System.Collections.Generic;

namespace RevitLintelsManager.Models;

/// <summary>Данные одного чтения диапазона для последующей записи без хранения объектов Revit.</summary>
internal sealed class ProcessingReadData {
    internal LintelFamilyFacts _lintelFamily { get; set; }
    internal Dictionary<string, (string Name, double Offset)> _openingPlanes { get; } = [];
    internal string _alignmentViewId { get; set; }
    internal LintelAnnotationIndex _annotations { get; set; }
    internal IReadOnlyList<EndWallSnapshot> _endWalls { get; set; } = [];
    internal IReadOnlyList<ManagerOpeningSnapshot> _matchOpenings { get; set; }
    internal IReadOnlyList<ManagerLintelSnapshot> _matchLintels { get; set; }
    internal MatchColumns<ManagerOpeningSnapshot> _openingCenters { get; set; }
    internal Dictionary<string, GeometryBounds> _matchHostBounds { get; } = [];
}

/// <summary>Имена опорных плоскостей и координата плоскости ширины в определении семейства.</summary>
internal readonly struct FamilyOriginFacts((string X, string Y, string Z)? full, (string Name, double Offset)? width) {
    public (string X, string Y, string Z)? Full { get; } = full;
    public (string Name, double Offset)? Width { get; } = width;
}

/// <summary>Границы стены для выбора соседей после изменения фактической ширины перемычки.</summary>
internal sealed class EndWallSnapshot(string uniqueId, GeometryBounds bounds, bool concrete) {
    internal string _uniqueId { get; } = uniqueId;
    internal GeometryBounds _bounds { get; } = bounds;
    internal bool _concrete { get; } = concrete;
}

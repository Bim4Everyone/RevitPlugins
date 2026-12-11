using System.Collections.Generic;

using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Models;

/// <summary>Факты экземпляра и техническая причина недоступности привязки для последующего анализа.</summary>
internal sealed class GeometryFacts(
    AlignmentPlanes placement,
    WallFrame wall,
    OpeningCut cut,
    AlignmentPlanes anchor,
    string limitationKey) {
    private readonly GeometryPoint? _searchTopCenter;

    /// <summary>Добавляет координаты открытого выреза или отдельную привязку верха для поиска.</summary>
    public GeometryFacts(
        AlignmentPlanes placement,
        WallFrame wall,
        string limitationKey,
        (GeometryPoint Center, double Width, double JambHeight)? openTop,
        GeometryPoint? searchTopCenter = null,
        bool hasConflictingCut = false)
        : this(placement, wall, null, null, limitationKey) {
        OpenTop = openTop;
        _searchTopCenter = searchTopCenter;
        HasConflictingCut = hasConflictingCut;
    }

    public AlignmentPlanes Placement { get; } = placement;
    public WallFrame Wall { get; } = wall;
    public OpeningCut Cut { get; } = cut;
    public IReadOnlyList<string> AdditionalCutWallIds { get; set; } = [];
    public (GeometryPoint Center, double Width, double JambHeight)? OpenTop { get; }
    public GeometryPoint? TopCenter => Cut?.TopCenter ?? OpenTop?.Center;
    public GeometryPoint? SearchTopCenter => TopCenter ?? _searchTopCenter;
    public bool CutClippedAtWallEnd { get; set; }

    public AlignmentPlanes SearchPlanes =>
        Cut?.TargetPlanes
        ?? (SearchTopCenter is { } center && Wall is not null
            ? new AlignmentPlanes(center, Wall.Along, Wall.Normal, new GeometryPoint(0, 0, 1))
            : null);

    public double? LowestSillElevation { get; set; }
    public AlignmentPlanes Anchor { get; } = anchor;
    public string LimitationKey { get; } = limitationKey;
    public bool HasConflictingCut { get; }
}

using System.Collections.Generic;
using System.Linq;

using RevitDocumenter.Models.RoomDimensions.Contours;
using RevitDocumenter.Models.RoomDimensions.Diagnostics;
using RevitDocumenter.Models.RoomDimensions.Geometry;
using RevitDocumenter.Models.RoomDimensions.Planning;

namespace RevitDocumenter.Models.RoomDimensions;

/// <summary>
/// Итог запуска образмеривания на виде.
/// </summary>
internal class RoomDimensioningResult {
    public int DeletedDimensionCount { get; set; }
    public int UnmatchedRoomCount { get; set; }
    public List<RoomRunResult> Rooms { get; } = [];
    public List<RoomRunResult> Areas { get; } = [];
    public List<string> AreaDiagnostics { get; } = [];
    public bool IgnoreRoomSeparationLines { get; set; }
    public bool IgnoreBeaconPartitions { get; set; }
    public bool DimensionWindows { get; set; }
    public bool DimensionDoors { get; set; }
    public bool AllowDimensionsInOpenings { get; set; }
    public bool DimensionWallThickness { get; set; }
    public bool SkipOverallForShortChains { get; set; }
    public int ShortChainMaxSegments { get; set; }
    public string BeaconPartitionText { get; set; }
    public IEnumerable<RoomRunResult> PlanningResults => IgnoreRoomSeparationLines || IgnoreBeaconPartitions
        ? Areas : Rooms;
    public int AreaErrorCount => Areas.Count(a => a.Contour.Error != null);

    /// <summary>
    /// Скрытые предупреждения Revit.
    /// </summary>
    public List<string> Warnings { get; set; } = [];

    /// <summary>
    /// Количество отладочных линий контура.
    /// </summary>
    public int DebugLineCount { get; set; }

    public string ImagePath { get; set; }
    public string ImageError { get; set; }

    public string DumpPath { get; set; }
    public string DumpError { get; set; }

    /// <summary>
    /// Диагностика потенциальных препятствий активного вида (D76), не влияет на раскладку.
    /// </summary>
    public object ViewDiagnostics { get; set; }

    public string ViewDiagnosticsError { get; set; }

    /// <summary>
    /// Дверные полотна для планировщика (D77), собираются и без режима отладки.
    /// </summary>
    public DoorObstacleResult DoorObstacles { get; set; } = new();
    public IReadOnlyList<OpeningFootprint> OpeningFootprints { get; set; } = [];

    public int RoomErrorCount => Rooms.Count(r => r.Contour.Error != null);
    public int LineCount => PlanningResults.Sum(r => r.Contour.Loops.Sum(l => l.Lines.Count()));
    public int LinesWithoutReferenceCount => PlanningResults.Sum(r => r.Contour.Loops.Sum(l => l.Lines.Count(x => x.Reference is null)));
    public int DimensionCount => PlanningResults.Sum(r => r.Dimensions.Count);
    public int DimensionOkCount => PlanningResults.Sum(r => r.Dimensions.Count(d => d.Status == "Ok"));
}

/// <summary>
/// Итог по одному помещению.
/// </summary>
internal class RoomRunResult {
    public RoomRunResult(RoomContour contour, IEnumerable<RoomContour> members = null) {
        Contour = contour;
        MemberContours = members?.ToList() ?? [];
    }

    public List<RoomContour> MemberContours { get; }

    public RoomContour Contour { get; }
    /// <summary>
    /// Размеры по контурам после удаления дублей и объединения в цепочки.
    /// </summary>
    public List<VirtualDimension> Dimensions { get; set; } = [];

    /// <summary>
    /// Журнал планирования размеров.
    /// </summary>
    public List<string> PlanningLog { get; } = [];

    public PlanningOptions PlanningOptions { get; set; }
}

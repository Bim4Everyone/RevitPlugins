namespace RevitLintelsManager.Models;

/// <summary>Значения настроенных параметров перемычки; опирание прочитано из параметров.</summary>
internal sealed class ManagerLintelSnapshot(
    ManagerFamilySnapshot element,
    double? openingWidthMm,
    double? wallThicknessMm,
    double? leftBearingMm,
    double? rightBearingMm,
    int? leftCorner,
    int? rightCorner,
    int? leftWelding,
    int? rightWelding,
    GeometryFacts geometry,
    string levelUniqueId,
    string createdPhaseUniqueId) {
    public string LevelUniqueId { get; } = levelUniqueId;
    public string CreatedPhaseUniqueId { get; } = createdPhaseUniqueId;
    public GeometryFacts Geometry { get; } = geometry;
    public ManagerFamilySnapshot Element { get; } = element;
    public double? OpeningWidthMm { get; } = openingWidthMm;
    public double? WallThicknessMm { get; } = wallThicknessMm;
    public double? LeftBearingMm { get; } = leftBearingMm;
    public double? RightBearingMm { get; } = rightBearingMm;
    public int? LeftCorner { get; } = leftCorner;
    public int? RightCorner { get; } = rightCorner;
    public int? LeftWelding { get; } = leftWelding;
    public int? RightWelding { get; } = rightWelding;
}

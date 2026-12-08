namespace RevitLintelsManager.Struct;

internal readonly struct WallMaterialInterval(string wallId, MaterialInterval interval) {

    public string WallId { get; } = wallId;
    public MaterialInterval Interval { get; } = interval;
}

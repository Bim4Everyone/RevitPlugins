using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Struct;

/// <summary>Ключ группировки по типам, статусам и фиксации.</summary>
internal readonly struct ManagerGroupKey(
    string openingTypeUniqueId,
    string lintelTypeUniqueId,
    ManagerElementStatus openingStatus,
    ManagerElementStatus lintelStatus,
    bool? isLintelFixed) {
    public string OpeningTypeUniqueId { get; } = openingTypeUniqueId;
    public string LintelTypeUniqueId { get; } = lintelTypeUniqueId;
    public ManagerElementStatus OpeningStatus { get; } = openingStatus;
    public ManagerElementStatus LintelStatus { get; } = lintelStatus;

    public bool IsFixed => OpeningStatus == ManagerElementStatus.Fixed || LintelStatus == ManagerElementStatus.Fixed;

    // У зафиксированных пар ключ одинаков независимо от того, где задан признак.
    private readonly bool? _isLintelFixed = lintelStatus == ManagerElementStatus.Fixed
        ? null
        : isLintelFixed;
}

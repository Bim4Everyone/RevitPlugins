using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Struct;

/// <summary>Назначение одной строки до подтверждения пользователем.</summary>
internal readonly struct ProcessingOperation(
    ManagerItemKey key,
    ManagerAction action,
    string openingTypeId,
    string lintelTypeId,
    string targetTypeId,
    ManagerCorrection corrections) {
    public ManagerItemKey Key { get; } = key;
    public ManagerAction Action { get; } = action;
    public string OpeningTypeId { get; } = openingTypeId;
    public string LintelTypeId { get; } = lintelTypeId;
    public string TargetTypeId { get; } = targetTypeId;
    public ManagerCorrection Corrections { get; } = corrections;
}

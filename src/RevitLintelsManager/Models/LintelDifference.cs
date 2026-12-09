using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

internal sealed class LintelDifference(
    LintelDifferenceCode code,
    string parameter = null,
    ManagerCorrection dimension = ManagerCorrection.None) {
    public LintelDifferenceCode Code { get; } = code;
    public string Parameter { get; } = parameter;

    public ManagerCorrection Correction { get; } = code switch {
        LintelDifferenceCode.Width => ManagerCorrection.Width,
        LintelDifferenceCode.Length => dimension,
        LintelDifferenceCode.Flag => ManagerCorrection.Attachments,
        LintelDifferenceCode.Along
            or LintelDifferenceCode.Across
            or LintelDifferenceCode.Height
            or LintelDifferenceCode.Orientation => ManagerCorrection.Position,
        _ => ManagerCorrection.None
    };
}

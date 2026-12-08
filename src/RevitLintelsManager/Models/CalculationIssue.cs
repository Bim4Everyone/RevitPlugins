using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

internal sealed class CalculationIssue(CalculationIssueCode code, BearingSide? side = null, string detail = null) {

    public CalculationIssueCode Code { get; } = code;
    public BearingSide? Side { get; } = side;
    public string Detail { get; } = detail;
}

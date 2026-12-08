namespace RevitLintelsManager.Models;

/// <summary>Физические стороны одного проёма до сопоставления с параметрами семейства.</summary>
internal sealed class OpeningBearingFacts(string openingId, SideBearingFacts left, SideBearingFacts right) {

    public string OpeningId { get; } = openingId;
    public SideBearingFacts Left { get; } = left;
    public SideBearingFacts Right { get; } = right;
}

using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Сохраняет каждое обнаруженное отличие и отдельно пригодность геометрии.</summary>
internal sealed class LintelComparison(IEnumerable<LintelDifference> differences) {
    public IReadOnlyList<LintelDifference> Differences { get; } = differences
        .ToList()
        .AsReadOnly();

    public ManagerCorrection Corrections =>
        Differences
            .Aggregate(
                ManagerCorrection.None,
                (corrections, difference) => corrections | difference.Correction);

    public bool RequiresReplacement =>
        Differences
            .Any(item => item.Code is LintelDifferenceCode.Family
                or LintelDifferenceCode.Type
                or LintelDifferenceCode.Level
                or LintelDifferenceCode.CreatedPhase
                or LintelDifferenceCode.DemolishedPhase);

    public bool PositionKnown =>
        Differences
            .All(item => item.Code != LintelDifferenceCode.GeometryUnavailable);

    public bool RequiresPositionCorrection => (Corrections & ManagerCorrection.Position) != ManagerCorrection.None;
    public bool RequiresCorrection => Corrections != ManagerCorrection.None;

    public bool LockMissing =>
        Differences
            .Any(item => item.Code == LintelDifferenceCode.LockMissing);
}

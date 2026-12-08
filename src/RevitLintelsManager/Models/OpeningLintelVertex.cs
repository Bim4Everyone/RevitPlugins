using System.Collections.Generic;

namespace RevitLintelsManager.Models;

internal sealed class OpeningLintelVertex(ManagerOpeningSnapshot opening, ManagerLintelSnapshot lintel) {

    public ManagerOpeningSnapshot Opening { get; } = opening;
    public ManagerLintelSnapshot Lintel { get; } = lintel;
    public string Id => Opening?.Element.UniqueId ?? Lintel.Element.UniqueId;
    public List<MatchContact> Contacts { get; } = [];
    public MatchContact Best { get; set; }
    public int NearestCount { get; set; }
    public int ClaimCount { get; set; }
    public string LimitationKey { get; set; }
    public bool HasConflictingCut { get; set; }
}

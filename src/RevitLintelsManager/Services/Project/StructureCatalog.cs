using System.Collections.Generic;

using RevitLintelsManager.Models;

namespace RevitLintelsManager.Services.Project;

internal sealed class StructureCatalog {
    public List<StructureCandidate> Upper { get; } = [];
    public List<StructureCandidate> Sides { get; } = [];
    public List<StructureCandidate> EndWalls { get; } = [];
    public bool UpperIncomplete { get; set; }
    public bool MasonryIncomplete { get; set; }
    public bool SidesIncomplete { get; set; }
    public int UnreadableCount { get; set; }
}

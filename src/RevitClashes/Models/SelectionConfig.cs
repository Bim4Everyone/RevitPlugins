using System.Collections.Generic;

namespace RevitClashDetective.Models;

internal class SelectionConfig {
    public List<string> Filters { get; set; } = [];
    public List<string> Files { get; set; } = [];
}

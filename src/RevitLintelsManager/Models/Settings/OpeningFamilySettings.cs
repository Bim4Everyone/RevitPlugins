using System.Collections.Generic;

namespace RevitLintelsManager.Models.Settings;

internal class OpeningFamilySettings {
    public IEnumerable<string> FamilyNames { get; set; }
}

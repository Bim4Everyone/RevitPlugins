using System.Collections.Generic;

using pyRevitLabs.Json;

namespace RevitLintelsManager.Models.Settings;

[method: JsonConstructor]
internal class OpeningFamilySettings(IEnumerable<string> familyNames) {

    public IEnumerable<string> FamilyNames { get; } = familyNames;
}

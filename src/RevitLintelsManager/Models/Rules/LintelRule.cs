using pyRevitLabs.Json;

namespace RevitLintelsManager.Models.Rules;

[method: JsonConstructor]
internal class LintelRule(int minWidth = 0, int maxWidth = 0, int wallSupport = 0, string lintelType = null) {

    public int MinWidth { get; } = minWidth;
    public int MaxWidth { get; } = maxWidth;
    public int WallSupport { get; } = wallSupport;
    public string LintelType { get; } = lintelType;
}

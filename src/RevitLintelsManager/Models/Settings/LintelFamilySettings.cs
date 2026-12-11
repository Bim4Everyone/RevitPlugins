using pyRevitLabs.Json;

namespace RevitLintelsManager.Models.Settings;

[method: JsonConstructor]
internal class LintelFamilySettings(
    string lintelFamily,
    string lintelWidth,
    string lintelThickness,
    string lintelRightOffset,
    string lintelLeftOffset,
    string lintelRightCorner,
    string lintelLeftCorner,
    string lintelRightWelding,
    string lintelLeftWelding) {
    public string LintelFamily { get; } = lintelFamily;
    public string LintelWidth { get; } = lintelWidth;
    public string LintelThickness { get; } = lintelThickness;
    public string LintelRightOffset { get; } = lintelRightOffset;
    public string LintelLeftOffset { get; } = lintelLeftOffset;
    public string LintelRightCorner { get; } = lintelRightCorner;
    public string LintelLeftCorner { get; } = lintelLeftCorner;
    public string LintelRightWelding { get; } = lintelRightWelding;
    public string LintelLeftWelding { get; } = lintelLeftWelding;
}

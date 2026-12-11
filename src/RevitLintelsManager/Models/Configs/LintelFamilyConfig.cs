using dosymep.Bim4Everyone;

namespace RevitLintelsManager.Models.Configs;

internal class LintelFamilyConfig(
    RevitFamily revitLintelFamily,
    RevitParam lintelWidth,
    RevitParam lintelThickness,
    RevitParam lintelRightOffset,
    RevitParam lintelLeftOffset,
    RevitParam lintelRightCorner,
    RevitParam lintelLeftCorner,
    RevitParam lintelRightWelding,
    RevitParam lintelLeftWelding) {
    public RevitFamily RevitLintelFamily { get; } = revitLintelFamily;
    public RevitParam LintelWidth { get; } = lintelWidth;
    public RevitParam LintelThickness { get; } = lintelThickness;
    public RevitParam LintelRightOffset { get; } = lintelRightOffset;
    public RevitParam LintelLeftOffset { get; } = lintelLeftOffset;
    public RevitParam LintelRightCorner { get; } = lintelRightCorner;
    public RevitParam LintelLeftCorner { get; } = lintelLeftCorner;
    public RevitParam LintelRightWelding { get; } = lintelRightWelding;
    public RevitParam LintelLeftWelding { get; } = lintelLeftWelding;
}

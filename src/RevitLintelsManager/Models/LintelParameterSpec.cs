using System.Collections.Generic;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Сопоставление роли параметра с настройками и независимым типом значения.</summary>
internal sealed class LintelParameterSpec(
    LintelParameterRole role,
    LintelParameterKind kind,
    BearingSide? familySide = null) {
    public LintelParameterRole Role { get; } = role;
    public LintelParameterKind Kind { get; } = kind;
    public BearingSide? FamilySide { get; } = familySide;

    public static IReadOnlyList<LintelParameterSpec> All { get; } = new List<LintelParameterSpec> {
        new(LintelParameterRole.Width, LintelParameterKind.LengthMm),
        new(LintelParameterRole.Thickness, LintelParameterKind.LengthMm),
        new(LintelParameterRole.LeftOffset, LintelParameterKind.LengthMm, BearingSide.Left),
        new(LintelParameterRole.RightOffset, LintelParameterKind.LengthMm, BearingSide.Right),
        new(LintelParameterRole.LeftCorner, LintelParameterKind.YesNo, BearingSide.Left),
        new(LintelParameterRole.RightCorner, LintelParameterKind.YesNo, BearingSide.Right),
        new(LintelParameterRole.LeftWelding, LintelParameterKind.YesNo, BearingSide.Left),
        new(LintelParameterRole.RightWelding, LintelParameterKind.YesNo, BearingSide.Right),
        new(LintelParameterRole.Fixation, LintelParameterKind.YesNo)
    }.AsReadOnly();
}

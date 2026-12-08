using System.Collections.Generic;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Сопоставление роли параметра с настройками и независимым типом значения.</summary>
internal sealed class LintelParameterSpec(string key, LintelParameterKind kind, BearingSide? familySide = null) {
    public string Key { get; } = key;
    public LintelParameterKind Kind { get; } = kind;
    public BearingSide? FamilySide { get; } = familySide;

    public static IReadOnlyList<LintelParameterSpec> All { get; } = new List<LintelParameterSpec> {
        new(nameof(Configs.LintelFamilyConfig.LintelWidth), LintelParameterKind.LengthMm),
        new(nameof(Configs.LintelFamilyConfig.LintelThickness), LintelParameterKind.LengthMm),
        new(nameof(Configs.LintelFamilyConfig.LintelLeftOffset), LintelParameterKind.LengthMm, BearingSide.Left),
        new(nameof(Configs.LintelFamilyConfig.LintelRightOffset), LintelParameterKind.LengthMm, BearingSide.Right),
        new(nameof(Configs.LintelFamilyConfig.LintelLeftCorner), LintelParameterKind.YesNo, BearingSide.Left),
        new(nameof(Configs.LintelFamilyConfig.LintelRightCorner), LintelParameterKind.YesNo, BearingSide.Right),
        new(nameof(Configs.LintelFamilyConfig.LintelLeftWelding), LintelParameterKind.YesNo, BearingSide.Left),
        new(nameof(Configs.LintelFamilyConfig.LintelRightWelding), LintelParameterKind.YesNo, BearingSide.Right),
        new(nameof(Configs.LintelManagerConfig.LintelFixParam), LintelParameterKind.YesNo)
    }.AsReadOnly();
}

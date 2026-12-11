using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Подготовленное значение сопоставленного параметра экземпляра.</summary>
internal sealed class LintelParameterValue(
    LintelParameterRole role,
    string name,
    LintelParameterKind kind,
    double? lengthMm,
    bool? yesNo) {
    public LintelParameterRole Role { get; } = role;
    public string Name { get; } = name;
    public LintelParameterKind Kind { get; } = kind;
    public double? LengthMm { get; } = lengthMm;
    public bool? YesNo { get; } = yesNo;
}

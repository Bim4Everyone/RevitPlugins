using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Исходные и итоговые длины в мм, контакты и крепления одной физической стороны.</summary>
internal sealed class BearingResult(
    BearingSide side,
    double availableMm,
    double bearingMm,
    double minimumMm,
    BearingContact contact,
    bool? corner,
    bool? welding) {
    public BearingSide Side { get; } = side;
    public double AvailableMm { get; } = availableMm;
    public double BearingMm { get; } = bearingMm;
    public double MinimumMm { get; } = minimumMm;
    public BearingContact Contact { get; } = contact;
    public bool? Corner { get; } = corner;
    public bool? Welding { get; } = welding;
}

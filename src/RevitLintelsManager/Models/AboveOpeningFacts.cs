using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Факты одного проёма. Координаты O и интервалы от него заданы во внутренних единицах Revit.</summary>
internal sealed class AboveOpeningFacts(
    string openingId,
    CentralMasonry masonry,
    UpperStructureResult upper,
    UpperStructureHit structureAtHead = null,
    OpeningCut confirmedCut = null) {
    public string OpeningId { get; } = openingId;
    public CentralMasonry Masonry { get; } = masonry;
    public UpperStructureResult Upper { get; } = upper;
    public OpeningCut ConfirmedCut { get; } = confirmedCut;

    public UpperStructureHit LimitingStructure {
        get {
            if(structureAtHead is not null) {
                return structureAtHead;
            }

            if(Masonry?.HasMaterial != false
               || Upper?.State != UpperStructureState.Found) {
                return null;
            }

            var nearest = Upper.Nearest[0];
            return Masonry.Intervals.Count == 0 || Masonry.Intervals[0].Start >= nearest.DistanceFeet
                ? nearest
                : null;
        }
    }

    /// <summary>Определяет, позволяет ли измеренная геометрия пропустить подбор перемычки.</summary>
    public bool CanSkipLintelDesign(bool hasExistingLintel, double minimumMm) {
        return structureAtHead is not null
               || (hasExistingLintel
                   ? LimitingStructure is not null
                   : Masonry?.IsInsufficientForInstallation(minimumMm) == true);
    }
}

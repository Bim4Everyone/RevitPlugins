using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Факты одного проёма. Координаты O и интервалы от него заданы во внутренних единицах Revit.</summary>
internal sealed class AboveOpeningFacts(string openingId, CentralMasonry masonry, UpperStructureResult upper) {
    /// <summary>Фиксирует прямое примыкание плиты к верху проёма, достаточное для завершения подбора.</summary>
    internal AboveOpeningFacts(string openingId, UpperStructureResult touchingSlabs)
        : this(openingId, null, touchingSlabs) {
        SlabAtHead = touchingSlabs.Nearest[0];
    }

    public UpperStructureHit SlabAtHead { get; }
    public string OpeningId { get; } = openingId;
    public CentralMasonry Masonry { get; } = masonry;
    public UpperStructureResult Upper { get; } = upper;

    /// <summary>Ближайшая конструкция, до которой от верха проёма подтверждено отсутствие кладки.</summary>
    public UpperStructureHit LimitingStructure {
        get {
            if(SlabAtHead is not null) {
                return SlabAtHead;
            }
            if(Masonry?.HasMaterial != false || Upper?.State != UpperStructureState.Found) {
                return null;
            }
            var nearest = Upper.Nearest[0];
            return Masonry.Intervals.Count == 0 || Masonry.Intervals[0].Start >= nearest.DistanceFeet ? nearest : null;
        }
    }

    /// <summary>Определяет, позволяет ли измеренная геометрия пропустить подбор перемычки.</summary>
    public bool CanSkipLintelDesign(bool hasExistingLintel, double minimumMm) {
        return SlabAtHead is not null || (hasExistingLintel ? LimitingStructure is not null
            : Masonry?.IsInsufficientForInstallation(minimumMm) == true);
    }
}

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Факты одного проёма. Координаты O и интервалы от него заданы во внутренних единицах Revit.</summary>
internal sealed class AboveOpeningFacts(string openingId, CentralMasonry masonry, UpperStructureResult upper) {
    private readonly UpperStructureHit _slabAtHead;

    /// <summary>Фиксирует прямое примыкание плиты к верху проёма, достаточное для завершения подбора.</summary>
    internal AboveOpeningFacts(string openingId, UpperStructureResult touchingSlabs)
        : this(openingId, null, touchingSlabs) {
        _slabAtHead = touchingSlabs.Nearest[0];
    }

    public string OpeningId { get; } = openingId;
    public CentralMasonry Masonry { get; } = masonry;
    public UpperStructureResult Upper { get; } = upper;

    public UpperStructureHit LimitingStructure {
        get {
            if(_slabAtHead is not null) {
                return _slabAtHead;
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
        return _slabAtHead is not null
               || (hasExistingLintel
                   ? LimitingStructure is not null
                   : Masonry?.IsInsufficientForInstallation(minimumMm) == true);
    }
}

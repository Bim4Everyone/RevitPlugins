using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Models;

/// <summary>Состояние измерения верхней конструкции; одинаковая высота сохраняет всех ближайших участников.</summary>
internal enum UpperStructureState { Absent, Found, Ambiguous, Unavailable }

/// <summary>Материал верхней конструкции по настроенным перечням типов.</summary>
internal enum UpperStructureMaterial { Unknown, Concrete, Steel }

/// <summary>Факты одного проёма. Координаты O и интервалы от него заданы во внутренних единицах Revit.</summary>
internal sealed class AboveOpeningFacts(string openingId,
    CentralMasonry masonry, UpperStructureResult upper) {
    /// <summary>Фиксирует прямое примыкание плиты к верху проёма, достаточное для завершения подбора.</summary>
    internal AboveOpeningFacts(string openingId, UpperStructureResult touchingSlabs)
        : this(openingId, null, touchingSlabs) {
        _slabAtHead = touchingSlabs.Nearest[0];
    }

    internal UpperStructureHit _slabAtHead { get; }
    public string OpeningId { get; } = openingId;
    public CentralMasonry Masonry { get; } = masonry;
    public UpperStructureResult Upper { get; } = upper;

    /// <summary>Ближайшая конструкция, до которой от верха проёма подтверждено отсутствие кладки.</summary>
    public UpperStructureHit LimitingStructure {
        get {
            if(_slabAtHead is not null) {
                return _slabAtHead;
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
        return _slabAtHead is not null || (hasExistingLintel ? LimitingStructure is not null
            : Masonry?.IsInsufficientForInstallation(minimumMm) == true);
    }
}

/// <summary>Материал стены-хоста вдоль центральной вертикали. Неизвестные значения сохраняются как null.</summary>
internal sealed class CentralMasonry(IReadOnlyList<MaterialInterval> intervals, double minimumMm, double roundoffFeet,
    string limitation = null) : ContinuousMaterial(intervals, minimumMm, roundoffFeet, limitation) {
    private readonly double _roundoffMm = Math.Max(SystemPluginConfig._matchRoundoffMm,
        RevitGeometry.ToMillimeters(roundoffFeet));
    public double? HeightMm => LengthMm;

    /// <summary>Подтверждает отсутствие кладки или её высоту ниже порога установки.</summary>
    public bool IsInsufficientForInstallation(double minimum) {
        return CalculationNumbers.IsFinite(minimum) && minimum >= 0 && HeightMm is double height
            && height >= 0 && (height == 0 || height + _roundoffMm < minimum);
    }
}

/// <summary>Расстояние до первого входа и вид верхней конструкции.</summary>
internal sealed class UpperStructureHit(string category,
    double distanceFeet, bool isSlab, bool isLinked, UpperStructureMaterial material) {
    public string Category { get; } = category;
    public bool IsSlab { get; } = isSlab;
    public bool IsLinked { get; } = isLinked;
    public UpperStructureMaterial Material { get; } = material;
    public double DistanceFeet { get; } = distanceFeet;
}

/// <summary>Ближайшие подтверждённые пересечения и степень достоверности их положения.</summary>
internal sealed class UpperStructureResult {
    /// <summary>Сравнивает входы и нижнюю границу возможного, но неподтверждённого контакта.</summary>
    public UpperStructureResult(IReadOnlyList<UpperStructureHit> hits, double epsilon, double? unknownFromFeet) {
        double nearest = hits.Count > 0 ? hits.Min(hit => hit.DistanceFeet) : double.PositiveInfinity;
        if(unknownFromFeet.HasValue && unknownFromFeet.Value <= nearest + epsilon) {
            State = UpperStructureState.Unavailable;
            return;
        }
        Nearest = hits.Where(hit => hit.DistanceFeet <= nearest + epsilon).ToList().AsReadOnly();
        if(Nearest.Count > 0) {
            State = Nearest.Count == 1 ? UpperStructureState.Found : UpperStructureState.Ambiguous;
        } else {
            State = UpperStructureState.Absent;
        }
    }

    public UpperStructureState State { get; }
    public IReadOnlyList<UpperStructureHit> Nearest { get; } = Array.Empty<UpperStructureHit>();
}

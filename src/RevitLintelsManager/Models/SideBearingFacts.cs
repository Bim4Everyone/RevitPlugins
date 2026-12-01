using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Models;

/// <summary>Физическая сторона проёма относительно направленной оси стены.</summary>
internal enum BearingSide { Left, Right }

/// <summary>Материал ближайшей ограничивающей конструкции в пределах опирания на данной стороне.</summary>
internal enum BearingContact { None, Concrete, Steel, Ambiguous, Unavailable }

/// <summary>Расстояния до сечений конструкции в пределах толщины перемычки, в футах от кромки проёма.</summary>
internal sealed class BearingIntersection(bool concrete, bool steel,
    IReadOnlyList<double> distances) {
    public bool Concrete { get; } = concrete;
    public bool Steel { get; } = steel;
    public IReadOnlyList<double> Distances { get; } = distances;
}

/// <summary>Независимые числовые факты одной стороны; null сохраняет неизвестное значение.</summary>
internal sealed class SideBearingFacts {
    /// <summary>Находит ближайшую грань ЖБ или металла от кромки проёма независимо от торца кладки.</summary>
    public SideBearingFacts(BearingSide side,
        double? ruleMm, double roundoffFeet, IReadOnlyList<BearingIntersection> intersections,
        bool incomplete, Func<ContinuousMaterial> readMasonry) {
        Side = side;
        RoundoffFeet = roundoffFeet;
        RuleMm = ruleMm;
        if(!ruleMm.HasValue) {
            Limitation = "Не определён диапазон правила для ширины проёма и типа стены.";
            Contact = BearingContact.Unavailable;
            return;
        }
        if(incomplete || intersections.Any(hit => hit.Distances is null)) {
            Contact = BearingContact.Unavailable;
            Limitation = "Не удалось проверить геометрию всех возможных примыканий.";
            return;
        }
        double ruleEnd = RevitGeometry.ToInternalLength(ruleMm.Value);
        // Пересечение с гранью Revit даёт погрешность и при номинально целом расстоянии до конструкции.
        double contactRoundoff = Math.Max(roundoffFeet, RevitGeometry.ToInternalLength(SystemPluginConfig._matchRoundoffMm));
        var contacts = intersections.SelectMany(hit => hit.Distances
            .Where(distance => distance <= ruleEnd + contactRoundoff)
            .Select(distance => (Distance: Math.Max(0, distance), hit.Concrete, hit.Steel))).ToList();
        if(contacts.Count == 0) {
            var masonry = readMasonry();
            AvailableFeet = masonry.LengthFeet;
            if(!AvailableFeet.HasValue) {
                Contact = BearingContact.Unavailable;
                Limitation = masonry.Limitation ?? "Не удалось определить доступную длину кладки.";
            }
            return;
        }
        double nearest = contacts.Min(hit => hit.Distance);
        AvailableFeet = nearest;
        RoundoffFeet = contactRoundoff;
        var limiting = contacts.Where(hit => hit.Distance <= nearest + RevitGeometry._lengthEpsilon).ToList();
        bool concrete = limiting.Any(hit => hit.Concrete);
        bool steel = limiting.Any(hit => hit.Steel);
        if(concrete && steel) {
            Contact = BearingContact.Ambiguous;
            Limitation = "На одной границе подтверждены и ЖБ, и металлическое примыкания.";
            return;
        }
        Contact = concrete ? BearingContact.Concrete : BearingContact.Steel;
    }

    public BearingSide Side { get; }
    /// <summary>Расстояние до конструкции либо непрерывная длина кладки при отсутствии конструкции.</summary>
    public double? AvailableFeet { get; }
    public double RoundoffFeet { get; }
    public double? RuleMm { get; }
    public BearingContact Contact { get; }
    public string Limitation { get; }
}

/// <summary>Физические стороны одного проёма до сопоставления с параметрами семейства.</summary>
internal sealed class OpeningBearingFacts(string openingId, SideBearingFacts left, SideBearingFacts right) {
    public string OpeningId { get; } = openingId;
    public SideBearingFacts Left { get; } = left;
    public SideBearingFacts Right { get; } = right;
}

using System.Collections.Generic;
using System.Linq;

namespace RevitLintelsManager.Models;

/// <summary>Физическая сторона проёма относительно направленной оси стены.</summary>
internal enum BearingSide { Left, Right }

/// <summary>Результат проверки непосредственного примыкания на данной стороне.</summary>
internal enum BearingContact { None, Concrete, Steel, Ambiguous, Unavailable }

/// <summary>Фактически рассмотренное тело. Дистанции в футах от кромки проёма наружу.</summary>
internal sealed class BearingIntersection(bool concrete, bool steel,
    IReadOnlyList<MaterialInterval> intervals) {
    public bool Concrete { get; } = concrete;
    public bool Steel { get; } = steel;
    public IReadOnlyList<MaterialInterval> Intervals { get; } = intervals;
}

/// <summary>Независимые числовые факты одной стороны; null сохраняет неизвестное значение.</summary>
internal sealed class SideBearingFacts {
    /// <summary>Оценивает измеренную кладку и материал непосредственно за её концом.</summary>
    public SideBearingFacts(BearingSide side,
        ContinuousMaterial masonry, double? ruleMm, double roundoffFeet,
        IReadOnlyList<BearingIntersection> intersections, bool incomplete) {
        Side = side;
        AvailableFeet = masonry.LengthFeet;
        AvailableMm = masonry.LengthMm;
        RoundoffFeet = roundoffFeet;
        RuleMm = ruleMm;
        if(!AvailableMm.HasValue || !ruleMm.HasValue) {
            Limitation = masonry.Limitation ?? "Не определён диапазон правила для ширины проёма и типа стены.";
            Contact = BearingContact.Unavailable;
            return;
        }
        double roundoffMm = RevitGeometry.ToMillimeters(roundoffFeet);
        if(AvailableMm.Value + roundoffMm < ruleMm.Value) {
            if(incomplete || intersections.Any(hit => hit.Intervals is null)) {
                Contact = BearingContact.Unavailable;
                Limitation = "Не удалось проверить геометрию всех возможных примыканий.";
                return;
            }
            double end = AvailableFeet.Value;
            // Стык тел сопоставляется в пределах точности пересечения. Тело должно продолжаться за кладкой.
            var contacts = intersections.Where(hit => hit.Intervals.Any(interval =>
                interval.Start <= end + RevitGeometry._lengthEpsilon
                && interval.End > end + roundoffFeet)).ToList();
            bool concrete = contacts.Any(hit => hit.Concrete);
            bool steel = contacts.Any(hit => hit.Steel);
            if(concrete && steel) {
                Contact = BearingContact.Ambiguous;
                Limitation = "На одной границе подтверждены и ЖБ, и металлическое примыкания.";
                return;
            }
            Contact = concrete ? BearingContact.Concrete : steel ? BearingContact.Steel : BearingContact.None;
        }
    }

    public BearingSide Side { get; }
    public double? AvailableMm { get; }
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

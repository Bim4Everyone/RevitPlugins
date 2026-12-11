using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Geometry;

namespace RevitLintelsManager.Models;

/// <summary>Независимые числовые факты одной стороны; null сохраняет неизвестное значение.</summary>
internal sealed class SideBearingFacts {
    /// <summary>Находит ближайшую грань ЖБ или металла от кромки проёма независимо от торца кладки.</summary>
    public SideBearingFacts(
        BearingSide side,
        double? ruleMm,
        double roundoffFeet,
        IReadOnlyList<BearingIntersection> intersections,
        bool incomplete,
        Func<ContinuousMaterial> readMasonry) {
        Side = side;
        RoundoffFeet = roundoffFeet;
        RuleMm = ruleMm;
        if(!ruleMm.HasValue) {
            LimitationKey = "Geometry.Limitation.PlacementRangeUnavailable";
            Contact = BearingContact.Unavailable;
            return;
        }

        if(incomplete
           || intersections
               .Any(hit => hit.Distances is null)) {
            Contact = BearingContact.Unavailable;
            LimitationKey = "Geometry.Limitation.BearingContactsUnavailable";
            return;
        }

        double ruleEnd = RevitGeometry.ToInternalLength(ruleMm.Value);
        // Пересечение с гранью Revit даёт погрешность и при номинально целом расстоянии до конструкции.
        double contactRoundoff = Math.Max(
            roundoffFeet,
            RevitGeometry.ToInternalLength(PluginConfig.SystemPluginConfig.MatchRoundoffMm));
        var contacts = intersections
            .SelectMany(hit => hit.Distances
                .Where(distance => distance <= ruleEnd + contactRoundoff)
                .Select(distance => (Distance: Math.Max(0, distance), hit.Concrete, hit.Steel)))
            .ToList();
        if(contacts.Count == 0) {
            var masonry = readMasonry();
            AvailableFeet = masonry.LengthFeet;
            if(!AvailableFeet.HasValue) {
                Contact = BearingContact.Unavailable;
                LimitationKey = masonry.LimitationKey ?? "Geometry.Limitation.MasonryLengthUnavailable";
            }

            return;
        }

        double nearest = contacts
            .Min(hit => hit.Distance);
        AvailableFeet = nearest;
        RoundoffFeet = contactRoundoff;
        var limiting = contacts
            .Where(hit => hit.Distance <= nearest + RevitGeometry._lengthEpsilon)
            .ToList();
        bool concrete = limiting
            .Any(hit => hit.Concrete);
        bool steel = limiting
            .Any(hit => hit.Steel);
        if(concrete && steel) {
            Contact = BearingContact.Ambiguous;
            LimitationKey = "Geometry.Limitation.MixedBearingContact";
            return;
        }

        Contact = concrete
            ? BearingContact.Concrete
            : BearingContact.Steel;
    }

    public BearingSide Side { get; }
    public double? AvailableFeet { get; }
    public double RoundoffFeet { get; }
    public double? RuleMm { get; }
    public BearingContact Contact { get; }
    public string LimitationKey { get; }
}

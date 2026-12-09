using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Ближайшие подтверждённые пересечения и степень достоверности их положения.</summary>
internal sealed class UpperStructureResult {
    /// <summary>Сравнивает входы и нижнюю границу возможного, но неподтверждённого контакта.</summary>
    public UpperStructureResult(IReadOnlyList<UpperStructureHit> hits, double epsilon, double? unknownFromFeet) {
        double nearest = hits.Count > 0
            ? hits
                .Min(hit => hit.DistanceFeet)
            : double.PositiveInfinity;
        if(unknownFromFeet.HasValue
           && unknownFromFeet.Value <= nearest + epsilon) {
            State = UpperStructureState.Unavailable;
            return;
        }

        Nearest = hits
            .Where(hit => hit.DistanceFeet <= nearest + epsilon)
            .ToList()
            .AsReadOnly();
        if(Nearest.Count > 0) {
            State = Nearest.Count == 1
                ? UpperStructureState.Found
                : UpperStructureState.Ambiguous;
        } else {
            State = UpperStructureState.Absent;
        }
    }

    public UpperStructureState State { get; }
    public IReadOnlyList<UpperStructureHit> Nearest { get; } = Array.Empty<UpperStructureHit>();
}

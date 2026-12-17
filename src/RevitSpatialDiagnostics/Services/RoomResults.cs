using System;
using System.Collections.Generic;
using System.Linq;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services;

/// <summary>Сопоставляет две проверки одного помещения по исходной геометрии, а не по тексту таблицы.</summary>
internal static class RoomResults {
    /// <summary>Отличает изменение строки, исходных сегментов и доступности проверки.</summary>
    public static bool Same(SpatialItem previous, SpatialItem next) {
        if(previous.Id != next.Id || previous.Number != next.Number || previous.Name != next.Name
           || previous.Level != next.Level || previous.Phase != next.Phase || previous.Section != next.Section
           || previous.Notice != next.Notice || previous.IssueCount != next.IssueCount
           || previous.Boundary.Count != next.Boundary.Count) {
            return false;
        }

        return previous.Boundary
            .Zip(next.Boundary, SamePart)
            .All(equal => equal);
    }

    /// <summary>Сравнивает исходные участки без привязки к порядку сегментов и номеру петли.</summary>
    public static IEnumerable<string> ChangedSources(
        IReadOnlyList<BoundaryPart> before,
        IReadOnlyList<BoundaryPart> after) {
        var old = before.ToLookup(part => part.SourceId);
        var current = after.ToLookup(part => part.SourceId);
        var sources = old
            .Select(group => group.Key)
            .Union(current.Select(group => group.Key));
        foreach(string source in sources) {
            if(source.Length > 0 && !source.StartsWith("-1/", StringComparison.Ordinal)
               && !SameSegments(old[source], current[source])) {
                yield return source;
            }
        }
    }

    /// <summary>Сначала сохраняет номера в тех же точках, затем сопоставляет сместившиеся пары источников.</summary>
    public static void KeepNumbers(SpatialItem previous, SpatialItem next) {
        if(previous.Issues is not { Count: > 0 } old || next.Issues is not { Count: > 0 } current) {
            return;
        }

        var available = old.ToList();
        var numbers = new Dictionary<ContourIssue, int>();
        Match(current, available, numbers, SameLocation);
        Match(current, available, numbers, SameSources);
        int last = old.Max(issue => issue.Number);
        var ordered = new List<ContourIssue>();
        foreach(var issue in current) {
            if(!numbers.TryGetValue(issue, out int number)) {
                number = ++last;
            }

            ordered.Add(new ContourIssue(number, issue.Type, issue.Value, issue.Recommendation) {
                Finding = issue.Finding
            });
        }

        next.Issues = ordered
            .OrderBy(issue => issue.Number)
            .ToList();
    }

    // Не присваивает один старый номер двум находкам даже при повторении общей пары элементов.
    private static void Match(
        IEnumerable<ContourIssue> issues,
        List<ContourIssue> available,
        Dictionary<ContourIssue, int> numbers,
        Func<ContourFinding, ContourFinding, bool> matches) {
        foreach(var issue in issues) {
            if(numbers.ContainsKey(issue) || issue.Finding is not ContourFinding target) {
                continue;
            }

            var match = available
                .Where(old => old.Finding?.Kind == target.Kind && matches(old.Finding, target))
                .OrderBy(old => (old.Finding!.Marker - target.Marker).LengthSquared)
                .FirstOrDefault();
            if(match != null) {
                numbers.Add(issue, match.Number);
                available.Remove(match);
            }
        }
    }

    // Учитывает обратное направление обхода границы.
    private static bool SameLocation(ContourFinding first, ContourFinding second) {
        var a = first.Target;
        var b = second.Target;
        return first.Marker == second.Marker
            && ((a.Start == b.Start && a.End == b.End) || (a.Start == b.End && a.End == b.Start));
    }

    // Порядок ветвей при повторном получении петель может измениться.
    private static bool SameSources(ContourFinding first, ContourFinding second) {
        string a = first.First.SourceId;
        string b = first.Second.SourceId;
        return a.Length > 0 && b.Length > 0
            && !a.StartsWith("-1/", StringComparison.Ordinal) && !b.StartsWith("-1/", StringComparison.Ordinal)
            && ((a == second.First.SourceId && b == second.Second.SourceId)
                || (a == second.Second.SourceId && b == second.First.SourceId));
    }

    // Сопоставляет каждый сегмент ровно один раз, включая совпадающие участки одного источника.
    private static bool SameSegments(IEnumerable<BoundaryPart> before, IEnumerable<BoundaryPart> after) {
        var remaining = after.ToList();
        foreach(var part in before) {
            int index = remaining.FindIndex(other => SameGeometry(part, other) || Reversed(part, other));
            if(index < 0) {
                return false;
            }

            remaining.RemoveAt(index);
        }

        return remaining.Count == 0;
    }

    // Смена направления обхода сама по себе не меняет общую границу.
    private static bool Reversed(BoundaryPart a, BoundaryPart b) {
        return a.Start == b.End && a.End == b.Start && a.Center == b.Center && a.Sweep == -b.Sweep
            && (a.Sketch ?? []).SequenceEqual((b.Sketch ?? []).Reverse());
    }

    // Сравнивает все исходные точки без округления размеров микроразрывов.
    private static bool SamePart(BoundaryPart a, BoundaryPart b) {
        return a.Loop == b.Loop && a.Index == b.Index && a.SourceId == b.SourceId
            && SameGeometry(a, b);
    }

    // Для поиска общей границы номер позиции в петле значения не имеет.
    private static bool SameGeometry(BoundaryPart a, BoundaryPart b) {
        return a.Start == b.Start && a.End == b.End && a.Center == b.Center && a.Sweep == b.Sweep
            && (a.Sketch ?? []).SequenceEqual(b.Sketch ?? []);
    }
}

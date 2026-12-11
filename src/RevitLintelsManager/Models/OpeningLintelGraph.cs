using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Разрешает конкуренцию за пару по всему документу до проекции результата на диапазон менеджера.</summary>
internal sealed class OpeningLintelGraph(
    IEnumerable<ManagerOpeningSnapshot> openings,
    IEnumerable<ManagerLintelSnapshot> lintels,
    double epsilon) {
    private readonly double _epsilon = epsilon;

    private readonly Dictionary<string, OpeningLintelVertex> _vertices = openings
        .Select(opening => new OpeningLintelVertex(opening, null))
        .Concat(
            lintels
                .Select(lintel => new OpeningLintelVertex(null, lintel)))
        .ToDictionary(vertex => vertex.Id);

    /// <summary>Одно сравнение плоскостей служит общей мерой для независимого выбора с обеих сторон.</summary>
    public void Record(string opening, string lintel, PlaneDeviation deviation) {
        var contact = new MatchContact(opening, lintel, deviation);
        _vertices[opening].Contacts.Add(contact);
        _vertices[lintel].Contacts.Add(contact);
    }

    /// <summary>Сохраняет первую установленную причину неполноты поиска.</summary>
    public void MarkIncomplete(string id, string reasonKey, bool hasConflictingCut = false) {
        var vertex = _vertices[id];
        vertex.LimitationKey ??= reasonKey;
        vertex.HasConflictingCut |= hasConflictingCut;
    }

    /// <summary>Строит строки диапазона с обоими участниками подтверждённых и смещённых пар.</summary>
    public IReadOnlyList<OpeningLintelMatch> Resolve(bool catalogIncomplete) {
        foreach(var vertex in _vertices.Values) {
            vertex.Best = null;
            vertex.NearestCount = 0;
            vertex.ClaimCount = 0;
        }

        foreach(var vertex in _vertices.Values) {
            CountClaims(vertex);
        }

        var rows = new List<OpeningLintelMatch>();
        var emitted = new HashSet<string>();
        foreach(var vertex in _vertices.Values) {
            if(!emitted.Add(vertex.Id)) {
                continue;
            }

            var state = Classify(vertex, catalogIncomplete, out string reasonKey, out var conflict);
            if(state is MatchState.Confirmed or MatchState.Shifted) {
                var partner = Other(vertex, vertex.Best);
                emitted.Add(partner.Id);
                rows.Add(
                    new OpeningLintelMatch(
                        vertex.Opening ?? partner.Opening,
                        vertex.Lintel ?? partner.Lintel,
                        state,
                        vertex.Contacts
                            .Union(partner.Contacts)));
            } else {
                rows.Add(
                    new OpeningLintelMatch(vertex.Opening, vertex.Lintel, state, vertex.Contacts, reasonKey, conflict));
            }
        }

        return rows.AsReadOnly();
    }

    // Предпочитает совпавшие плоскости, затем ближайшую привязку. Все равноудалённые кандидаты получают претензию.
    private void CountClaims(OpeningLintelVertex source) {
        if(source.Contacts.Count == 0) {
            return;
        }

        bool shifted = source.Contacts
            .All(c => c.Deviation.IsShifted);
        var candidates = source.Contacts
            .Where(c => c.Deviation.IsShifted == shifted);
        double minimum = candidates
            .Min(c => c.Deviation.Distance);
        foreach(var contact in candidates
                    .Where(c => c.Deviation.Distance <= minimum + _epsilon)) {
            source.Best = contact;
            source.NearestCount++;
            Other(source, contact).ClaimCount++;
        }
    }

    // Проверяет взаимность и число претендентов до объединения элементов в одну строку.
    private MatchState Classify(
        OpeningLintelVertex source,
        bool catalogIncomplete,
        out string reasonKey,
        out OpeningConflict conflict) {
        reasonKey = source.LimitationKey;
        conflict = OpeningConflict.None;
        if(catalogIncomplete || reasonKey is not null) {
            reasonKey ??= "Manager.MatchLimitation.PartialCatalog";
            if(source.HasConflictingCut) {
                conflict = OpeningConflict.IntersectingCuts;
            }

            return MatchState.Incomplete;
        }

        if(source.Best is null) {
            return MatchState.NoCandidate;
        }

        var partner = Other(source, source.Best);
        if(source.NearestCount > 1
           || source.ClaimCount > 1
           || partner.NearestCount > 1
           || partner.ClaimCount > 1) {
            var lintel = source.Lintel is not null
                ? source
                : partner;
            if(lintel.NearestCount > 1
               || lintel.ClaimCount > 1) {
                conflict = OpeningConflict.CompetingOpenings;
            }

            return MatchState.Ambiguous;
        }

        if(partner.LimitationKey is not null) {
            reasonKey = partner.LimitationKey;
            if(partner.HasConflictingCut) {
                conflict = OpeningConflict.IntersectingCuts;
            }

            return MatchState.Incomplete;
        }

        if(partner.Best != source.Best) {
            return MatchState.OneWay;
        }

        return source.Best.Deviation.IsShifted
            ? MatchState.Shifted
            : MatchState.Confirmed;
    }

    // Возвращает второй конец данного геометрического контакта.
    private OpeningLintelVertex Other(OpeningLintelVertex source, MatchContact contact) {
        return _vertices[source.Opening is null
            ? contact.OpeningId
            : contact.LintelId];
    }
}

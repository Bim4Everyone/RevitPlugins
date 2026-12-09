using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Одна строка диапазона. Два снимка вместе публикуются при взаимно однозначной связи.</summary>
internal sealed class OpeningLintelMatch(
    ManagerOpeningSnapshot opening,
    ManagerLintelSnapshot lintel,
    MatchState state,
    IEnumerable<MatchContact> contacts,
    string limitationKey = null,
    OpeningConflict conflict = OpeningConflict.None) {
    private readonly RetainedLintelEnds _retainedEnds;

    /// <summary>Добавляет независимый результат чтения замка уже сопоставленной пары.</summary>
    public OpeningLintelMatch(OpeningLintelMatch pair, LintelLockFacts lockFacts)
        : this(pair.Opening, pair.Lintel, pair.State, pair.Contacts, pair.LimitationKey, pair.Conflict) {
        LockFacts = lockFacts;
        _retainedEnds = pair._retainedEnds;
    }

    /// <summary>Добавляет признаки сохранения каждого фактического конца отдельно.</summary>
    public OpeningLintelMatch(OpeningLintelMatch pair, RetainedLintelEnds retainedEnds)
        : this(pair, pair.LockFacts) {
        _retainedEnds = retainedEnds;
    }

    public ManagerOpeningSnapshot Opening { get; } = opening;
    public ManagerLintelSnapshot Lintel { get; } = lintel;
    public MatchState State { get; } = state;

    public IReadOnlyList<MatchContact> Contacts { get; } = contacts
        .ToList()
        .AsReadOnly();

    public string LimitationKey { get; } = limitationKey;
    public OpeningConflict Conflict { get; } = conflict;
    public LintelLockFacts LockFacts { get; }

    /// <summary>Сохраняет существующий конец в соседней стене, пока в зоне опирания нет ограничивающей конструкции.</summary>
    public RetainedLintelEnds GetRetainedEnds(LintelCalculation calculation) {
        var ends = _retainedEnds;
        if(ends == RetainedLintelEnds.None
           || calculation?.Target?.GetPhysicalLeft(Lintel?.Geometry?.Placement) is not { } physicalLeft) {
            return ends;
        }

        var left = physicalLeft == BearingSide.Left
            ? RetainedLintelEnds.Left
            : RetainedLintelEnds.Right;
        var right = physicalLeft == BearingSide.Left
            ? RetainedLintelEnds.Right
            : RetainedLintelEnds.Left;
        if(calculation.Left?.Contact is BearingContact.Concrete or BearingContact.Steel or BearingContact.Ambiguous) {
            ends &= ~left;
        }

        if(calculation.Right?.Contact is BearingContact.Concrete or BearingContact.Steel or BearingContact.Ambiguous) {
            ends &= ~right;
        }

        return ends;
    }

    /// <summary>Учитывает экземпляры, конкурентов и отклонения, определяющие результат проверки пары.</summary>
    internal bool HasSameMatch(OpeningLintelMatch other) {
        if(Opening != other.Opening
           || Lintel != other.Lintel
           || State != other.State
           || Conflict != other.Conflict
           || LimitationKey != other.LimitationKey
           || Contacts.Count != other.Contacts.Count) {
            return false;
        }

        for(int i = 0; i < Contacts.Count; i++) {
            var contact = Contacts[i];
            var saved = other.Contacts[i];
            if(contact != saved
               && (contact.OpeningId != saved.OpeningId
                   || contact.LintelId != saved.LintelId
                   || !contact.Deviation.HasSameValues(saved.Deviation))) {
                return false;
            }
        }

        return true;
    }
}

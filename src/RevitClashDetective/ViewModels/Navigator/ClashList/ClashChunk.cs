using System;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

internal sealed class ClashChunk : IEquatable<ClashChunk> {
    public ClashChunk(int first, int last) {
        First = first;
        Last = last;
    }

    public int First { get; }
    public int Last { get; }
    public bool IsWhole => First == 0;

    public bool Equals(ClashChunk other) {
        return other is not null && First == other.First && Last == other.Last;
    }

    public override bool Equals(object obj) {
        return Equals(obj as ClashChunk);
    }

    public override int GetHashCode() {
        return (First, Last).GetHashCode();
    }

    public override string ToString() {
        return $"[{First}...{Last}]";
    }
}

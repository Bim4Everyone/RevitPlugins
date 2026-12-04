using System;

namespace RevitClashDetective.Models.Value;

internal abstract class ParamValue<T> : ParamValue, IComparable<ParamValue<T>> where T : IComparable {
    public ParamValue() {

    }

    public ParamValue(T value, string stringValue) {
        TValue = value;
        DisplayValue = stringValue ?? TValue?.ToString();
    }

    public ParamValue(T value) {
        TValue = value;
        DisplayValue = TValue?.ToString();
    }

    public T TValue { get; set; }
    public override object Value => TValue;

    public override int CompareTo(ParamValue other) {
        return CompareTo(other as ParamValue<T>);
    }

    public int CompareTo(ParamValue<T> other) {
        return other == null
            ? base.CompareTo(other)
            : TValue.CompareTo(other.TValue);
    }
}

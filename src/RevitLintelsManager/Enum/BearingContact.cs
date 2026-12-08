namespace RevitLintelsManager.Enum;

/// <summary>Материал ближайшей ограничивающей конструкции в пределах опирания на данной стороне.</summary>
internal enum BearingContact {
    None,
    Concrete,
    Steel,
    Ambiguous,
    Unavailable
}

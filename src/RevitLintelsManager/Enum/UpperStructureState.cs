namespace RevitLintelsManager.Enum;

/// <summary>Состояние измерения верхней конструкции; одинаковая высота сохраняет всех ближайших участников.</summary>
internal enum UpperStructureState {
    Absent,
    Found,
    Ambiguous,
    Unavailable
}

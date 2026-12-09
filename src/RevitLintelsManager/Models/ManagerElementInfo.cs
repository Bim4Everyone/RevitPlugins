namespace RevitLintelsManager.Models;

/// <summary>Подготовленные сведения; DisplayId позволяет явно показать внешний ID без числового ID Revit.</summary>
/// <remarks>Принадлежность к группе может быть известна отдельно от её имени.</remarks>
internal sealed class ManagerElementInfo(
    string familyName,
    string worksetName,
    string levelName,
    string groupName,
    bool? isFixed,
    long? elementId,
    string displayId = null,
    ManagerElementPhases phases = null,
    bool? isInGroup = null) {
    public string FamilyName { get; } = familyName;
    public string WorksetName { get; } = worksetName;
    public string LevelName { get; } = levelName;
    public string GroupName { get; } = groupName;
    public bool? IsInGroup { get; } = isInGroup;
    public bool? IsFixed { get; } = isFixed;
    public long? ElementId { get; } = elementId;
    public string DisplayId { get; } = displayId;
    public ManagerElementPhases Phases { get; } = phases;

    /// <summary>Сравнивает сведения, которые отображаются в строке и мини-окне.</summary>
    public bool HasSameValues(ManagerElementInfo other) {
        return other is not null
               && FamilyName == other.FamilyName
               && WorksetName == other.WorksetName
               && LevelName == other.LevelName
               && GroupName == other.GroupName
               && IsInGroup == other.IsInGroup
               && IsFixed == other.IsFixed
               && ElementId == other.ElementId
               && DisplayId == other.DisplayId
               && (Phases is null
                   ? other.Phases is null
                   : Phases.HasSameValues(other.Phases));
    }
}

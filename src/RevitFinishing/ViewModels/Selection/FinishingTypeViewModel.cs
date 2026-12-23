using Autodesk.Revit.DB;

namespace RevitFinishing.ViewModels.Selection;

internal class FinishingTypeViewModel(ElementType type) : SelectionItemViewModel(GetDisplayName(type)) {
    public ElementId TypeId { get; } = type.Id;
    public string UniqueId { get; } = type.UniqueId;

    // Уточняет типоразмер семейством, если оно задано.
    private static string GetDisplayName(ElementType type) {
        return string.IsNullOrWhiteSpace(type.FamilyName) ? type.Name : $"{type.FamilyName}: {type.Name}";
    }
}

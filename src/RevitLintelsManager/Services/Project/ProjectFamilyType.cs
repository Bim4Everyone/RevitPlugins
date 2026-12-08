using Autodesk.Revit.DB;

namespace RevitLintelsManager.Services.Project;

internal sealed class ProjectFamilyType(FamilySymbol symbol, Family family, bool isOpening) {

    public FamilySymbol Symbol { get; } = symbol;
    public string FamilyUniqueId { get; } = family.UniqueId;
    public string FamilyName { get; } = family.Name;
    public string TypeUniqueId { get; } = symbol.UniqueId;
    public string TypeName { get; } = symbol.Name;
    public bool IsOpening { get; } = isOpening;
}

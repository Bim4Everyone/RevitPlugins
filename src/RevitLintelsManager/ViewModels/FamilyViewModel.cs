using System.Collections.Generic;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;

using RevitLintelsManager.Models;

namespace RevitLintelsManager.ViewModels;

internal class FamilyViewModel(string name, string categoryName, RevitFamily revitFamily) : ItemCheckViewModel(name) {
    public string CategoryName { get; } = categoryName;
    public RevitFamily RevitFamily { get; } = revitFamily;
    public Family Family => RevitFamily?.Family;
    public IEnumerable<RevitParam> OrderedParams => RevitFamily?.OrderedParams ?? [];
}

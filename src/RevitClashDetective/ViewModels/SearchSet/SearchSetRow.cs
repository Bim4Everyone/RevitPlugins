using RevitClashDetective.Models.Clashes;

namespace RevitClashDetective.ViewModels.SearchSet;

internal sealed class SearchSetRow {
    public SearchSetRow(
        ElementModel element,
        string file,
        string category,
        long id,
        string familyName,
        string name) {
        Element = element;
        File = file;
        Category = category;
        Id = id;
        FamilyName = familyName;
        Name = name;
    }

    public ElementModel Element { get; }
    public string File { get; }
    public string Category { get; }
    public long Id { get; }
    public string FamilyName { get; }
    public string Name { get; }
}

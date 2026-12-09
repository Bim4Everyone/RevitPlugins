using Autodesk.Revit.DB;

namespace RevitLintelsManager.Models;

/// <summary>Конструкция выбранной стадии и её принадлежность перечням на срок чтения.</summary>
internal sealed class StructureCandidate(
    long id,
    string uniqueId,
    BuiltInCategory category,
    bool concrete,
    bool steel,
    GeometryBounds bounds) {
    public long Id { get; } = id;
    public GeometryBounds Bounds { get; } = bounds;
    public string UniqueId { get; } = uniqueId;
    public BuiltInCategory Category { get; } = category;
    public bool Concrete { get; } = concrete;
    public bool Steel { get; } = steel;
    public bool Masonry => Category == BuiltInCategory.OST_Walls && !Concrete && !Steel;
}

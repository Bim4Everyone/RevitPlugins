using System.Collections.Generic;

using Autodesk.Revit.DB;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Данные плана на время сеанса. Объекты View и Room между вызовами Revit не хранятся.</summary>
internal sealed class CachedPlan(ElementId id, string uniqueId, string name, ElementId level) {
    public ElementId Id { get; } = id;
    public string UniqueId { get; } = uniqueId;
    public string Name { get; } = name;
    public ElementId Level { get; } = level;
    public ElementId Template { get; set; } = ElementId.InvalidElementId;
    public ElementId Primary { get; set; } = ElementId.InvalidElementId;
    public ElementId Phase { get; set; } = ElementId.InvalidElementId;
    public bool Prepared { get; set; }
    public PlanCrop? Crop { get; set; }
    public Dictionary<ElementId, RoomPlanResult> Rooms { get; } = [];
}

namespace RevitSpatialDiagnostics.Models;

/// <summary>Ссылка на подходящий план внутри документа сеанса.</summary>
internal sealed class PlanChoice(string uniqueId, string name) {
    public string UniqueId { get; } = uniqueId;
    public string Name { get; } = name;
}

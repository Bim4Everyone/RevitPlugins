using System.Collections.Generic;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Снимок объекта. Отсутствие результата отличается от проверки без находок.</summary>
internal class SpatialItem {
    public string UniqueId { get; set; } = string.Empty;
    public bool HasNotice => !string.IsNullOrEmpty(Notice);
    public string Notice { get; set; } = string.Empty;
    public IReadOnlyList<BoundaryPart> Boundary { get; set; } = [];
    public string Number { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Level { get; set; } = string.Empty;
    public string Phase { get; set; } = string.Empty;
    public string Section { get; set; } = string.Empty;
    public string Scheme { get; set; } = string.Empty;
    public bool IsSelectedInModel { get; set; }
    public IReadOnlyList<ContourIssue>? Issues { get; set; }
    public int? IssueCount => Issues?.Count;
    public string DisplayName => $"{Number} - {Name}";
}

namespace RevitSpatialDiagnostics.Models;

/// <summary>Строка результата с номером метки внутри выбранного объекта.</summary>
internal class ContourIssue(int number, string type, string value, string recommendation) {
    public ContourFinding? Finding { get; set; }
    public int Number { get; } = number;
    public string Type { get; } = type;
    public string Value { get; } = value;
    public string Recommendation { get; } = recommendation;
}

namespace RevitLintelsManager.Models;

/// <summary>Измерения для двух конкретных наборов плоскостей.</summary>
internal sealed class MatchContact(string openingId, string lintelId, PlaneDeviation deviation) {

    public string OpeningId { get; } = openingId;
    public string LintelId { get; } = lintelId;
    public PlaneDeviation Deviation { get; } = deviation;
}

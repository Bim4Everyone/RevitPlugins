using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Расстояние до первого входа и вид верхней конструкции.</summary>
internal sealed class UpperStructureHit(
    string category,
    double distanceFeet,
    bool isSlab,
    bool isLinked,
    UpperStructureMaterial material) {
    public string Category { get; } = category;
    public bool IsSlab { get; } = isSlab;
    public bool IsLinked { get; } = isLinked;
    public UpperStructureMaterial Material { get; } = material;
    public double DistanceFeet { get; } = distanceFeet;
}

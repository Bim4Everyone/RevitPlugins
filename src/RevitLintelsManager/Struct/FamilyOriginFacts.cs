namespace RevitLintelsManager.Struct;

/// <summary>Имена опорных плоскостей и координата плоскости ширины в определении семейства.</summary>
internal readonly struct FamilyOriginFacts((string X, string Y, string Z)? full, (string Name, double Offset)? width) {

    public (string X, string Y, string Z)? Full { get; } = full;
    public (string Name, double Offset)? Width { get; } = width;
}

namespace RevitLintelsManager.Models.Configs;

/// <summary>Неизменяемый диапазон ширины и выбранный тип перемычки.</summary>
internal sealed class LintelRuleSnapshot(int minWidth, int maxWidth, int wallSupport, string lintelType) {

    public int MinWidth { get; } = minWidth;
    public int MaxWidth { get; } = maxWidth;
    public int WallSupport { get; } = wallSupport;
    public string LintelType { get; } = lintelType;
}

namespace RevitLintelsManager.ViewModels;

/// <summary>Локализованная подпись и готовое значение поля.</summary>
internal sealed class ManagerDetailField(string label, string value) {

    public string Label { get; } = label;
    public string Value { get; } = value;
}

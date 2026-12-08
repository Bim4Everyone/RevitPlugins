using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Models;

/// <summary>Результат проверки сопоставления параметра в исходном документе.</summary>
internal sealed class LintelParameterFact(string name, LintelParameterState state) {

    public string Name { get; } = name;
    public LintelParameterState State { get; } = state;
}

using System;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.Struct;

/// <summary>Свойства параметра внутри семейства для сверки с текущими привязками проекта.</summary>
internal readonly struct LintelDefinitionParameter(LintelParameterState state, bool instance, Guid? sharedId) {

    public LintelParameterState State { get; } = state;
    public bool Instance { get; } = instance;
    public Guid? SharedId { get; } = sharedId;
}

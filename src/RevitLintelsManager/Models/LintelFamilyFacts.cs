using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace RevitLintelsManager.Models;

/// <summary>Единицы значения для записи параметра экземпляра.</summary>
internal enum LintelParameterKind { LengthMm, YesNo }

/// <summary>Доступность настроенного параметра для отдельного экземпляра.</summary>
internal enum LintelParameterState { Writable, Missing, Ambiguous, Incompatible, Type, ReadOnly, Unavailable }

/// <summary>Сопоставление роли параметра с настройками и независимым типом значения.</summary>
internal sealed class LintelParameterSpec(string key, LintelParameterKind kind, BearingSide? familySide = null) {
    public string Key { get; } = key;
    public LintelParameterKind Kind { get; } = kind;
    public BearingSide? FamilySide { get; } = familySide;

    public static IReadOnlyList<LintelParameterSpec> All { get; } = new List<LintelParameterSpec> {
        new(nameof(Configs.LintelFamilyConfig.LintelWidth), LintelParameterKind.LengthMm),
        new(nameof(Configs.LintelFamilyConfig.LintelThickness), LintelParameterKind.LengthMm),
        new(nameof(Configs.LintelFamilyConfig.LintelLeftOffset), LintelParameterKind.LengthMm, BearingSide.Left),
        new(nameof(Configs.LintelFamilyConfig.LintelRightOffset), LintelParameterKind.LengthMm, BearingSide.Right),
        new(nameof(Configs.LintelFamilyConfig.LintelLeftCorner), LintelParameterKind.YesNo, BearingSide.Left),
        new(nameof(Configs.LintelFamilyConfig.LintelRightCorner), LintelParameterKind.YesNo, BearingSide.Right),
        new(nameof(Configs.LintelFamilyConfig.LintelLeftWelding), LintelParameterKind.YesNo, BearingSide.Left),
        new(nameof(Configs.LintelFamilyConfig.LintelRightWelding), LintelParameterKind.YesNo, BearingSide.Right),
        new(nameof(Configs.LintelManagerConfig.LintelFixParam), LintelParameterKind.YesNo)
    }.AsReadOnly();
}

/// <summary>Результат проверки сопоставления параметра в исходном документе.</summary>
internal sealed class LintelParameterFact(string name, LintelParameterState state) {
    public string Name { get; } = name;
    public LintelParameterState State { get; } = state;
}

/// <summary>Свойства параметра внутри семейства для сверки с текущими привязками проекта.</summary>
internal readonly struct LintelDefinitionParameter(LintelParameterState state, bool instance, Guid? sharedId) {
    internal LintelParameterState _state { get; } = state;
    internal bool _instance { get; } = instance;
    internal Guid? _sharedId { get; } = sharedId;
}

/// <summary>Сведения из редактора семейства, зависящие от сопоставлений параметров сессии.</summary>
internal sealed class LintelDefinitionFacts(int? left, IReadOnlyDictionary<string, LintelDefinitionParameter> parameters,
    bool complete, FamilyOriginFacts origin = default) {
    internal FamilyOriginFacts _origin { get; } = origin;
    internal int? _left { get; } = left;
    internal IReadOnlyDictionary<string, LintelDefinitionParameter> _parameters { get; } = parameters;
    internal bool _complete { get; } = complete;
}

/// <summary>Числовые факты загруженного семейства и контекст размещения.</summary>
internal sealed class LintelFamilyFacts(string familyId, IEnumerable<string> typeIds, int? familyLeftSign,
    IReadOnlyDictionary<string, LintelParameterFact> parameters, long? activeWorksetId) {
    public string FamilyId { get; } = familyId;
    internal FamilyOriginFacts _origin { get; set; }
    public IReadOnlyList<string> TypeIds { get; } = typeIds.ToList().AsReadOnly();
    public int? FamilyLeftSign { get; } = familyLeftSign;
    public IReadOnlyDictionary<string, LintelParameterFact> Parameters { get; } =
        new ReadOnlyDictionary<string, LintelParameterFact>(
            (parameters ?? new Dictionary<string, LintelParameterFact>()).ToDictionary(p => p.Key, p => p.Value));
    public long? ActiveWorksetId { get; } = activeWorksetId;

    /// <summary>Сверяет общие для всех проёмов входные данные подбора и размещения.</summary>
    internal bool HasSameDesignInputs(LintelFamilyFacts other) {
        return other is not null && FamilyId == other.FamilyId && FamilyLeftSign == other.FamilyLeftSign
            && ActiveWorksetId == other.ActiveWorksetId && TypeIds.SequenceEqual(other.TypeIds)
            && Parameters.Count == other.Parameters.Count && Parameters.All(pair =>
                other.Parameters.TryGetValue(pair.Key, out var saved) && pair.Value.Name == saved.Name
                && pair.Value.State == saved.State);
    }
}

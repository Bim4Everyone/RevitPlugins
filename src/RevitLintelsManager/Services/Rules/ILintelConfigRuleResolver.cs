using System.Collections.Generic;

using RevitLintelsManager.Models.Rules;

namespace RevitLintelsManager.Services.Rules;

/// <summary>Разрешает выбранные правила с учётом шаблона и файлов проекта.</summary>
internal interface ILintelConfigRuleResolver {

    IList<string> LoadErrors { get; }
    IList<LintelConfigRule> LintelConfigRules { get; }

    /// <summary>Находит конфигурацию по имени без учёта регистра.</summary>
    /// <param name="name">Имя конфигурации.</param>
    /// <returns>Правила или null.</returns>
    LintelConfigRule GetLintelConfigRule(string name);
}

using System.Collections.Generic;

using RevitLintelsManager.Models.Rules;

namespace RevitLintelsManager.Services.Rules;

internal static class LintelRuleValidator {
    /// <summary>Проверяет диапазон и доступность типоразмера в проекте.</summary>
    public static string GetErrorKey(LintelRule rule, int? previousMaxWidth, ISet<string> lintelTypes) {
        return GetDefinitionErrorKey(rule, previousMaxWidth)
               ?? (lintelTypes.Contains(rule.LintelType)
                   ? null
                   : "Validation.MissingLintelType");
    }

    /// <summary>Проверяет диапазон и имя типоразмера без обращения к каталогу проекта.</summary>
    internal static string GetDefinitionErrorKey(LintelRule rule, int? previousMaxWidth) {
        if(rule is null
           || rule.MinWidth <= 0
           || rule.MaxWidth < rule.MinWidth
           || rule.WallSupport <= 0) {
            return "Validation.RuleDimensions";
        }

        if(previousMaxWidth.HasValue
           && (long) previousMaxWidth.Value + 1 != rule.MinWidth) {
            return "Validation.RuleSequence";
        }

        return string.IsNullOrWhiteSpace(rule.LintelType)
            ? "Validation.MissingLintelType"
            : null;
    }
}

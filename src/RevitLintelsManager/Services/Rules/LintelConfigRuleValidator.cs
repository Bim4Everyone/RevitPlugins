using System;
using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Models.Rules;

namespace RevitLintelsManager.Services.Rules;

internal class LintelConfigRuleValidator {
    /// <summary>Сравнивает содержимое двух конфигураций с учётом порядка групп и диапазонов.</summary>
    public bool Validate(LintelConfigRule templateConfigRule, LintelConfigRule configRule) {
        if(templateConfigRule?.LintelPlaceRules is null
           || configRule?.LintelPlaceRules is null
           || !string.Equals(
               templateConfigRule.RuleConfigName,
               configRule.RuleConfigName,
               StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        var templateGroups = templateConfigRule.LintelPlaceRules
            .ToArray();
        var localGroups = configRule.LintelPlaceRules
            .ToArray();
        if(templateGroups.Length != localGroups.Length) {
            return false;
        }

        for(int index = 0; index < templateGroups.Length; index++) {
            var templateGroup = templateGroups[index];
            var localGroup = localGroups[index];
            if(templateGroup is null
               || localGroup is null
               || !string.Equals(
                   templateGroup.LintelPlaceRuleName,
                   localGroup.LintelPlaceRuleName,
                   StringComparison.Ordinal)
               || !ValidateLintelRules(templateGroup, localGroup)) {
                return false;
            }
        }

        return true;
    }

    /// <summary>Проверяет структуру корпоративных правил без привязки к типоразмерам проекта.</summary>
    internal bool IsValidTemplate(LintelConfigRule templateConfigRule) {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var group in templateConfigRule.LintelPlaceRules) {
            if(group is null
               || string.IsNullOrWhiteSpace(group.LintelPlaceRuleName)
               || !names.Add(group.LintelPlaceRuleName)
               || group.LintelRules is null) {
                return false;
            }

            int? previousMaxWidth = null;
            foreach(var rule in group.LintelRules) {
                if(LintelRuleValidator.GetDefinitionErrorKey(rule, previousMaxWidth) is not null) {
                    return false;
                }

                previousMaxWidth = rule.MaxWidth;
            }

            if(!previousMaxWidth.HasValue) {
                return false;
            }
        }

        return names.Count > 0;
    }

    // Сравнивает диапазоны в порядке следования.
    private static bool ValidateLintelRules(LintelPlaceRule templateGroup, LintelPlaceRule localGroup) {
        if(templateGroup.LintelRules is null
           || localGroup.LintelRules is null) {
            return templateGroup.LintelRules is null && localGroup.LintelRules is null;
        }

        var templateRules = templateGroup.LintelRules
            .ToArray();
        var localRules = localGroup.LintelRules
            .ToArray();
        if(templateRules.Length != localRules.Length) {
            return false;
        }

        for(int index = 0; index < templateRules.Length; index++) {
            if(!AreEqual(templateRules[index], localRules[index])) {
                return false;
            }
        }

        return true;
    }

    // Сравнивает сохраняемые значения одного диапазона.
    private static bool AreEqual(LintelRule templateRule, LintelRule localRule) {
        if(templateRule is null
           || localRule is null) {
            return templateRule is null && localRule is null;
        }

        return templateRule.MinWidth == localRule.MinWidth
               && templateRule.MaxWidth == localRule.MaxWidth
               && templateRule.WallSupport == localRule.WallSupport
               && string.Equals(templateRule.LintelType, localRule.LintelType, StringComparison.Ordinal);
    }
}

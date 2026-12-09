using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using dosymep.SimpleServices;

using RevitLintelsManager.Models;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.ViewModels;

/// <summary>Готовое содержимое мини-окна без API-объектов и ссылок на визуальные контейнеры.</summary>
internal sealed class ManagerDetailsViewModel {
    /// <summary>Подготавливает предоставленные сведения или диагностические причины.</summary>
    public ManagerDetailsViewModel(
        ManagerElementViewModel element,
        bool warnings,
        ILocalizationService localization,
        ManagerItemKey? itemKey = null,
        ManagerGroupKey? groupKey = null) {
        ItemKey = itemKey;
        GroupKey = groupKey;
        IsOpening = element.IsOpening;
        Subject = element.IsLintelNotRequired
            ? localization.GetLocalizedString("Manager.Status.LintelNotRequired")
            : element.TypeName;
        string family = element.Element?.Information?.FamilyName;
        FamilyCaption = !warnings || !string.IsNullOrWhiteSpace(family)
            ? string.Format(
                CultureInfo.CurrentCulture,
                localization.GetLocalizedString("Manager.Info.FamilyCaption"),
                Display(family, localization))
            : null;
        IsWarnings = warnings;
        IsAnalysisPending = warnings && element.IsAnalysisPending;
        HasWarnings = element.HasWarnings;
        IsFixed = element.IsFixed;
        Title = IsAnalysisPending || (warnings && element.IsLintelToRemove)
            ? element.StatusText
            : localization.GetLocalizedString(
                !warnings
                    ? IsOpening
                        ? "Manager.InformationOpening"
                        : "Manager.InformationLintel"
                    : IsFixed
                        ? "Manager.Status.Fixed"
                        : HasWarnings
                            ? "Manager.HasWarnings"
                            : "Manager.NoWarnings");
        Fields = warnings
            ? Array.Empty<ManagerDetailField>()
            : GetModelFields(element, localization);
        var elementWarnings = warnings
            ? Format(element.Element?.Diagnostics, localization)
            : Array.Empty<string>();
        var rowWarnings = warnings
            ? Format(
                element.RowDiagnostics
                    .Where(item => !item.IsInformational || element.IsLintelToRemove),
                localization)
            : [];
        var descriptions = elementWarnings
            .Concat(rowWarnings)
            .Where(description => !element.IsLintelMissing || description != Subject)
            .Distinct()
            .ToList();
        if(warnings
           && HasWarnings
           && !element.IsLintelMissing
           && descriptions.Count == 0) {
            descriptions.Add(element.StatusText);
        }

        Descriptions = IsStatusOk
            ? GetPositiveMessages(element, localization)
            : descriptions.AsReadOnly();
    }

    public string Title { get; }
    public ManagerItemKey? ItemKey { get; }
    public ManagerGroupKey? GroupKey { get; }
    public bool IsOpening { get; }
    public string Subject { get; }
    public string FamilyCaption { get; }
    public bool HasFamilyCaption => !string.IsNullOrEmpty(FamilyCaption);
    public bool IsWarnings { get; }
    public bool IsFixed { get; }
    public bool IsAnalysisPending { get; }
    public bool HasWarnings { get; }
    public bool IsStatusOk => IsWarnings && !HasWarnings && !IsAnalysisPending;
    public bool IsWarningStatus => IsWarnings && HasWarnings && !IsFixed;
    public IReadOnlyList<ManagerDetailField> Fields { get; }
    public bool HasFields => Fields.Count > 0;
    public IReadOnlyList<string> Descriptions { get; }
    public bool HasDescriptions => Descriptions.Count > 0;

    /// <summary>Возвращает локализованные значения сведений и диагностики для поиска без открытия мини-окна.</summary>
    public static IEnumerable<string> GetSearchValues(
        ManagerElementViewModel element,
        ILocalizationService localization) {
        if(element.ShowInformation) {
            var info = element.Element?.Information;
            yield return localization.GetLocalizedString("Manager.Info.Family")
                         + " "
                         + Display(info?.FamilyName, localization);
            yield return localization.GetLocalizedString("Manager.Info.Type") + " " + element.TypeName;
            foreach(var field in GetModelFields(element, localization)) {
                yield return field.Label + " " + field.Value;
            }
        }

        if(element.ShowStatus) {
            yield return element.TypeName;
            yield return element.StatusText;
            if(!element.IsAnalysisPending
               && !element.HasWarnings) {
                foreach(string message in GetPositiveMessages(element, localization)) {
                    yield return message;
                }
            }

            foreach(string message in Format(element.Element?.Diagnostics, localization)
                        .Concat(
                            Format(
                                element.RowDiagnostics
                                    .Where(item => !item.IsInformational || element.IsLintelToRemove),
                                localization))) {
                yield return message;
            }
        }
    }

    // Показывает подтверждённую причину пропуска подбора в строке и в заголовке её группы.
    private static IReadOnlyList<string> GetPositiveMessages(
        ManagerElementViewModel element,
        ILocalizationService localization) {
        var reasons = Format(
            element.RowDiagnostics
                .Where(item => item.IsInformational),
            localization);
        return reasons.Count > 0
            ? reasons
            : [
                localization.GetLocalizedString(
                    element.IsOpening
                        ? "Manager.CorrectOpening"
                        : "Manager.CorrectLintel")
            ];
    }

    // Собирает те же поля для мини-окна и поиска по данным экземпляра.
    private static IReadOnlyList<ManagerDetailField> GetModelFields(
        ManagerElementViewModel element,
        ILocalizationService localization) {
        var info = element.Element?.Information;
        var fields = new List<ManagerDetailField> {
            new(localization.GetLocalizedString("Manager.Info.Workset"), Display(info?.WorksetName, localization)),
            new(localization.GetLocalizedString("Manager.Info.Level"), Display(info?.LevelName, localization)),
            new(localization.GetLocalizedString("Manager.Info.Group"), GroupName(info, localization)),
            new(
                localization.GetLocalizedString(
                    element.IsOpening
                        ? "Manager.Info.FixedOpening"
                        : "Manager.Info.FixedLintel"),
                info?.IsFixed is bool isFixed
                    ? localization.GetLocalizedString(
                        isFixed
                            ? "Manager.Yes"
                            : "Manager.No")
                    : localization.GetLocalizedString("Manager.Unavailable"))
        };
        if(info?.Phases is { } phases) {
            fields.Add(
                new ManagerDetailField(
                    localization.GetLocalizedString("Manager.Info.CreatedPhase"),
                    DisplayPhase(phases.CreatedName, localization)));
            fields.Add(
                new ManagerDetailField(
                    localization.GetLocalizedString("Manager.Info.DemolishedPhase"),
                    DisplayPhase(phases.DemolishedName, localization)));
        }

        fields.Add(
            new ManagerDetailField(
                localization.GetLocalizedString("Manager.Info.Id"),
                info?.DisplayId
                ?? info?.ElementId?.ToString(CultureInfo.InvariantCulture)
                ?? localization.GetLocalizedString("Manager.Unavailable")));
        return fields.AsReadOnly();
    }

    // Отличает явно неназначенную стадию от недоступной.
    private static string DisplayPhase(string name, ILocalizationService localization) {
        return name == string.Empty
            ? localization.GetLocalizedString("Manager.No")
            : Display(name, localization);
    }

    // Показывает принадлежность к группе даже при недоступном имени группы.
    private static string GroupName(ManagerElementInfo info, ILocalizationService localization) {
        if(info?.IsInGroup == false
           || info?.GroupName == string.Empty) {
            return localization.GetLocalizedString("Manager.No");
        }

        return info?.IsInGroup == true && string.IsNullOrWhiteSpace(info.GroupName)
            ? localization.GetLocalizedString("Manager.Yes")
            : Display(info?.GroupName, localization);
    }

    // Неизвестные данные не заменяются предполагаемыми значениями.
    private static string Display(string value, ILocalizationService localization) {
        return string.IsNullOrWhiteSpace(value)
            ? localization.GetLocalizedString("Manager.Unavailable")
            : value;
    }

    // Форматирует причины и сообщения обработки для текущего языка.
    private static IReadOnlyList<string> Format(
        IEnumerable<ManagerDiagnostic> diagnostics,
        ILocalizationService localization) {
        return (diagnostics ?? Array.Empty<ManagerDiagnostic>())
            .Select(diagnostic => {
                string format = localization.GetLocalizedString(diagnostic.LocalizationKey);
                if(string.IsNullOrWhiteSpace(format)) {
                    return localization.GetLocalizedString("Manager.DiagnosticUnavailable");
                }

                try {
                    return string.Format(
                        CultureInfo.CurrentCulture,
                        format,
                        diagnostic.Arguments
                            .Cast<object>()
                            .ToArray());
                } catch(FormatException) {
                    return localization.GetLocalizedString("Manager.DiagnosticUnavailable");
                }
            })
            .Distinct()
            .ToList()
            .AsReadOnly();
    }
}

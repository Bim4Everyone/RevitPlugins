using System.Collections.Generic;
using System.Linq;

using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;

namespace RevitLintelsManager.ViewModels;

/// <summary>Отображает сведения элемента, не обращаясь к модели Revit.</summary>
internal sealed class ManagerElementViewModel(
    ManagerElementPresentation element,
    bool isOpening,
    ILocalizationService localization,
    bool showInformation = true,
    bool analysisPending = false,
    ManagerElementStatus absentStatus = ManagerElementStatus.Missing,
    bool rowIsFixed = false) : BaseViewModel {
    public ManagerElementPresentation Element => element;
    public bool IsOpening => isOpening;

    public IReadOnlyList<ManagerDiagnostic> RowDiagnostics { get; private set; } =
        new List<ManagerDiagnostic>().AsReadOnly();

    public bool IsLintelNotRequired =>
        !isOpening
        && element is null
        && absentStatus == ManagerElementStatus.LintelNotRequired;

    public bool IsLintelToRemove => !isOpening && element?.Status == ManagerElementStatus.LintelNotRequired;

    public bool IsLintelMissing => !isOpening && element is null && absentStatus == ManagerElementStatus.Missing;
    public bool IsFixed => rowIsFixed;
    public bool IsAnalysisPending => analysisPending;
    public bool ShowInformation => showInformation && element is not null;
    public bool ShowStatus => element is not null || !IsAnalysisPending;

    public string TypeName =>
        element is null
            ? localization.GetLocalizedString(GetPlaceholderKey())
            : string.IsNullOrWhiteSpace(element.TypeName)
                ? localization.GetLocalizedString("Manager.Unavailable")
                : element.TypeName;

    public string StatusText =>
        IsLintelToRemove
            ? localization.GetLocalizedString("Manager.Status.LintelToRemove")
            : IsLintelMissing && !IsAnalysisPending && !IsFixed
                ? TypeName
                : localization.GetLocalizedString("Manager.Status." + _status);

    public string InformationToolTip => localization.GetLocalizedString("Manager.Information");

    public string StatusToolTip =>
        IsAnalysisPending || IsFixed || IsLintelToRemove || IsLintelNotRequired
            ? StatusText
            : localization.GetLocalizedString(
                HasWarnings
                    ? "Manager.HasWarnings"
                    : "Manager.NoWarnings");

    public bool HasWarnings =>
        !IsAnalysisPending
        && ((!IsLintelNotRequired
             && _status != ManagerElementStatus.Correct)
            || element?.Diagnostics.Count > 0
            || RowDiagnostics
                .Any(diagnostic => !diagnostic.IsInformational));

    private bool _hasOpeningConflict =>
        element is null
        && !IsAnalysisPending
        && absentStatus is ManagerElementStatus.MultipleOpenings or ManagerElementStatus.OpeningConflict;

    private ManagerElementStatus _status =>
        IsFixed
            ? ManagerElementStatus.Fixed
            : element?.Status
              ?? (IsAnalysisPending
                  ? ManagerElementStatus.NotAnalyzed
                  : _hasOpeningConflict
                      ? ManagerElementStatus.Warning
                      : absentStatus);

    /// <summary>Привязывает диагностику строки, видимую в поле проёма или перемычки.</summary>
    /// <param name="diagnostics">Диагностика пары или агрегированного заголовка.</param>
    public void SetRowDiagnostics(IEnumerable<ManagerDiagnostic> diagnostics) {
        RowDiagnostics = diagnostics
            .Where(diagnostic => !isOpening || diagnostic.LocalizationKey != "Manager.Diagnostic.LintelMissing")
            .ToList()
            .AsReadOnly();
        RaisePropertyChanged(nameof(HasWarnings));
        RaisePropertyChanged(nameof(StatusToolTip));
    }

    /// <summary>Обновляет локализованные подписи без изменения имён элементов.</summary>
    public void RefreshLocalization() {
        RaisePropertyChanged(nameof(TypeName));
        RaisePropertyChanged(nameof(StatusText));
        RaisePropertyChanged(nameof(InformationToolTip));
        RaisePropertyChanged(nameof(StatusToolTip));
    }

    // Выбирает подпись пустого поля по результату сопоставления.
    private string GetPlaceholderKey() {
        if(!isOpening) {
            return absentStatus switch {
                ManagerElementStatus.LintelNotRequired => "Manager.LintelNotRequired",
                ManagerElementStatus.Warning => "Manager.Unmatched",
                _ => "Manager.NoLintel"
            };
        }

        return absentStatus switch {
            _ when IsAnalysisPending => "Manager.Unmatched",
            ManagerElementStatus.MultipleOpenings => "Manager.MultipleOpenings",
            ManagerElementStatus.Warning => "Manager.Unmatched",
            _ => "Manager.NoOpening"
        };
    }
}

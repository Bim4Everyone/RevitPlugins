using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;

using RevitLintelsManager.Enum;

namespace RevitLintelsManager.ViewModels;

/// <summary>Подпись операции; «Варианты» не входит в список операций.</summary>
internal sealed class ManagerActionViewModel(ManagerAction action, string titleKey, ILocalizationService localization)
    : BaseViewModel {
    private string _title = localization.GetLocalizedString(titleKey);

    public ManagerAction Action { get; } = action;
    public string Title => _title;

    /// <summary>Обновляет только подпись операции.</summary>
    /// <param name="localization">Существующий сервис локализации.</param>
    public void RefreshLocalization(ILocalizationService localization) {
        RaiseAndSetIfChanged(ref _title, localization.GetLocalizedString(titleKey), nameof(Title));
    }
}

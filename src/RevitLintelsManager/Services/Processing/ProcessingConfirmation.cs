using System.Windows;

using dosymep.SimpleServices;
using dosymep.WpfUI.Core.SimpleServices;

using RevitLintelsManager.Services.Settings;

namespace RevitLintelsManager.Services.Processing;

/// <summary>Корпоративный диалог с собственными подписями кнопок в пределах одного подтверждения.</summary>
internal sealed class ProcessingConfirmation(
    IUIThemeService theme,
    ILanguageService language,
    IUIThemeUpdaterService updater,
    ILocalizationService localization) : IProcessingConfirmation {
    /// <inheritdoc />
    public bool Show(int deleteCount, int replaceCount) {
        var context = new SettingsDialogContext(theme, language, updater, new ButtonLocalization(localization));
        var dialog = new WpfUIMessageBoxService(context, context) { AllowAttach = false };
        string message = (deleteCount, replaceCount) switch {
            (0, _) => localization.GetLocalizedString("Processing.ConfirmReplace", replaceCount),
            (_, 0) => localization.GetLocalizedString("Processing.ConfirmDelete", deleteCount),
            _ => localization.GetLocalizedString("Processing.Confirm", deleteCount, replaceCount)
        };
        return dialog.Show(
                   message,
                   localization.GetLocalizedString("Manager.Title"),
                   MessageBoxButton.OKCancel,
                   MessageBoxImage.Warning,
                   MessageBoxResult.Cancel)
               == MessageBoxResult.OK;
    }
}

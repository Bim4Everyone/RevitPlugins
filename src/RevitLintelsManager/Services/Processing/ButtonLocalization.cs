using System.Globalization;
using System.Windows;

using dosymep.SimpleServices;

namespace RevitLintelsManager.Services.Processing;

// Dosymep запрашивает подписи по фиксированным ключам. Переадресация действует только в этом диалоге.
internal sealed class ButtonLocalization(ILocalizationService source) : ILocalizationService {
    /// <inheritdoc />
    public string GetLocalizedString(string key) {
        return source.GetLocalizedString(GetResourceKey(key));
    }

    /// <inheritdoc />
    public string GetLocalizedString(string key, params object[] args) {
        return source.GetLocalizedString(GetResourceKey(key), args);
    }

    /// <inheritdoc />
    public void SetLocalization(CultureInfo culture) {
        source.SetLocalization(culture);
    }

    /// <inheritdoc />
    public void SetLocalization(CultureInfo culture, FrameworkElement element) {
        source.SetLocalization(culture, element);
    }

    // Берёт команду подтверждения и существующую подпись отмены из общего словаря текущего языка.
    private static string GetResourceKey(string key) {
        return key switch {
            "MessageBox.Ok" => "Processing.Continue",
            "MessageBox.Cancel" => "MainWindow.ButtonCancel",
            _ => key
        };
    }
}

using System;
using System.Globalization;

using dosymep.SimpleServices;

namespace RevitLintelsManager.Services.Session;

/// <summary>Отсоединяемые publishers для анонимных подписок платформенного окна.</summary>
internal sealed class WindowPlatformEvents : ILanguageService, IUIThemeService, IDisposable {
    private readonly ILanguageService _language;
    private readonly IUIThemeService _theme;
    private bool _isDisposed;

    /// <summary>Создаёт WindowPlatformEvents с переданными зависимостями.</summary>
    public WindowPlatformEvents(ILanguageService language, IUIThemeService theme) {
        _language = language;
        _theme = theme;
        HostLanguage = language.HostLanguage;
        HostTheme = theme.HostTheme;
        _language.LanguageChanged += OnLanguageChanged;
        _theme.UIThemeChanged += OnThemeChanged;
    }

    /// <inheritdoc />
    public void Dispose() {
        if(_isDisposed) {
            return;
        }

        _isDisposed = true;
        _language.LanguageChanged -= OnLanguageChanged;
        _theme.UIThemeChanged -= OnThemeChanged;
        LanguageChanged = null;
        UIThemeChanged = null;
    }

    public event Action<CultureInfo> LanguageChanged;

    public CultureInfo HostLanguage { get; private set; }

    public event Action<UIThemes> UIThemeChanged;
    public UIThemes HostTheme { get; private set; }

    // Передаёт смену языка только живому окну.
    private void OnLanguageChanged(CultureInfo language) {
        HostLanguage = language;
        LanguageChanged?.Invoke(language);
    }

    // Передаёт смену темы только живому окну.
    private void OnThemeChanged(UIThemes theme) {
        HostTheme = theme;
        UIThemeChanged?.Invoke(theme);
    }
}

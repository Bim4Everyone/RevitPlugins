using System;
using System.Globalization;

using dosymep.SimpleServices;

namespace RevitLintelsManager.Services.Settings;

internal class SettingsDialogContext(
    IUIThemeService themeService,
    ILanguageService languageService,
    IUIThemeUpdaterService themeUpdaterService,
    ILocalizationService localizationService)
    : IHasTheme, IHasLocalization {
    public event Action<CultureInfo> LanguageChanged {
        add => languageService.LanguageChanged += value;
        remove => languageService.LanguageChanged -= value;
    }

    public CultureInfo HostLanguage => languageService.HostLanguage;
    public ILocalizationService LocalizationService => localizationService;

    public event Action<UIThemes> ThemeChanged {
        add => themeService.UIThemeChanged += value;
        remove => themeService.UIThemeChanged -= value;
    }

    public UIThemes HostTheme => themeService.HostTheme;
    public IUIThemeUpdaterService ThemeUpdaterService => themeUpdaterService;
}

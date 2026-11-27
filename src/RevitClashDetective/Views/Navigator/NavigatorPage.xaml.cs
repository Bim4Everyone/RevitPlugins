using dosymep.SimpleServices;

namespace RevitClashDetective.Views.Navigator;

internal partial class NavigatorPage {
    public NavigatorPage() {
        InitializeComponent();
    }

    public NavigatorPage(
        ILoggerService loggerService,
        ILanguageService languageService,
        ILocalizationService localizationService,
        IUIThemeService uiThemeService,
        IUIThemeUpdaterService themeUpdaterService)
        : base(loggerService, languageService, localizationService, uiThemeService, themeUpdaterService) {
        InitializeComponent();
    }
}

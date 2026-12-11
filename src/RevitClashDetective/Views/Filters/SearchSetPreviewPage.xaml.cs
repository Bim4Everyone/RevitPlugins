using dosymep.SimpleServices;

namespace RevitClashDetective.Views.Filters;

internal partial class SearchSetPreviewPage {
    public SearchSetPreviewPage() {
        InitializeComponent();
    }

    public SearchSetPreviewPage(
        ILoggerService loggerService,
        ILanguageService languageService,
        ILocalizationService localizationService,
        IUIThemeService uiThemeService,
        IUIThemeUpdaterService themeUpdaterService)
        : base(loggerService, languageService, localizationService, uiThemeService, themeUpdaterService) {
        InitializeComponent();
    }
}

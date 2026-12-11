using dosymep.SimpleServices;

namespace RevitClashDetective.Views.Filters;

internal partial class SearchSetsPage {
    public SearchSetsPage() {
        InitializeComponent();
    }

    public SearchSetsPage(
        ILoggerService loggerService,
        ILanguageService languageService,
        ILocalizationService localizationService,
        IUIThemeService uiThemeService,
        IUIThemeUpdaterService themeUpdaterService)
        : base(loggerService, languageService, localizationService, uiThemeService, themeUpdaterService) {
        InitializeComponent();
    }
}

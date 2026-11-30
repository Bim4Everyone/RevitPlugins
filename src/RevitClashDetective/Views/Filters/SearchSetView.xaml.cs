using dosymep.SimpleServices;

namespace RevitClashDetective.Views.Filters;

public partial class SearchSetView {
    public SearchSetView(
        ILoggerService loggerService,
        ISerializationService serializationService,
        ILanguageService languageService,
        ILocalizationService localizationService,
        IUIThemeService uiThemeService,
        IUIThemeUpdaterService themeUpdaterService)
        : base(loggerService, serializationService, languageService, localizationService, uiThemeService, themeUpdaterService) {
        InitializeComponent();
    }

    public override string PluginName => nameof(RevitClashDetective);
    public override string ProjectConfigName => nameof(SearchSetView);
}

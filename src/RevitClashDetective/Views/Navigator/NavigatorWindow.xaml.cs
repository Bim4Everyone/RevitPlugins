using System;
using System.Windows;

using dosymep.SimpleServices;

using Ninject;

using Wpf.Ui;

namespace RevitClashDetective.Views.Navigator;

internal partial class NavigatorWindow : IDisposable {
    private readonly IKernel _kernel;

    public NavigatorWindow(
        IKernel kernel,
        NavigatorPage page,
        IContentDialogService contentDialogService,
        ILoggerService loggerService,
        ISerializationService serializationService,
        ILanguageService languageService,
        ILocalizationService localizationService,
        IUIThemeService uiThemeService,
        IUIThemeUpdaterService themeUpdaterService)
        : base(
            loggerService,
            serializationService,
            languageService,
            localizationService,
            uiThemeService,
            themeUpdaterService) {
        InitializeComponent();
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        contentDialogService.SetDialogHost(_rootContentDialog);
        _frame.Content = page ?? throw new ArgumentNullException(nameof(page));
    }

    public override string PluginName => nameof(RevitClashDetective);

    public override string ProjectConfigName => nameof(NavigatorWindow);

    public void Dispose() {
        _kernel?.Dispose();
    }

    private void ButtonCancel_Click(object sender, RoutedEventArgs e) {
        Close();
    }

    private void NavigatorWindow_OnClosed(object sender, EventArgs e) {
        Dispose();
    }
}

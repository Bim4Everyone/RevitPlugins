using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

using dosymep.SimpleServices;

using Ninject;

using RevitClashDetective.Services;
using RevitClashDetective.Views.Filters;
using RevitClashDetective.Views.Navigator;

using Wpf.Ui;
using Wpf.Ui.Abstractions;

namespace RevitClashDetective.Views;

internal partial class MainWindow : IDisposable {
    private IKernel _kernel;
    private int _disposed;

    public MainWindow(
        IKernel kernel,
        IContentDialogService contentDialogService,
        INavigationViewPageProvider navigationViewPageProvider,
        ClashDetectiveSession session,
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
        _rootNavigationView.SetPageProviderService(navigationViewPageProvider);
        session.SearchSetPreviewRequested += OnSearchSetPreviewRequested;
        session.SearchSetsRequested += OnSearchSetsRequested;
    }

    public override string PluginName => nameof(RevitClashDetective);

    public override string ProjectConfigName => nameof(MainWindow);

    internal void NavigateToNavigator() {
        Dispatcher.BeginInvoke(
            DispatcherPriority.Loaded,
            () => {
                if(_disposed == 0) {
                    _rootNavigationView.Navigate(typeof(NavigatorPage));
                }
            });
    }

    private void OnSearchSetPreviewRequested(object sender, SearchSetPreviewRequestedEventArgs e) {
        if(_disposed != 0) {
            return;
        }
        var page = _kernel.Get<SearchSetPreviewPage>();
        page.DataContext = e.Preview;
        _rootNavigationView.Navigate(typeof(SearchSetPreviewPage));
    }

    private void OnSearchSetsRequested(object sender, EventArgs e) {
        if(_disposed == 0) {
            _rootNavigationView.Navigate(typeof(SearchSetsPage));
        }
    }

    public void Dispose() {
        if(Interlocked.Exchange(ref _disposed, 1) == 0) {
            Interlocked.Exchange(ref _kernel, null)?.Dispose();
        }
    }

    private void ButtonCancel_Click(object sender, RoutedEventArgs e) {
        Close();
    }

    private void MainWindow_OnClosed(object sender, EventArgs e) {
        Dispose();
    }
}

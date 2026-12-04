using System;
using System.Windows;
using System.Windows.Threading;

using dosymep.SimpleServices;

using Ninject;

using RevitClashDetective.Services;
using RevitClashDetective.ViewModels;
using RevitClashDetective.ViewModels.Navigator;
using RevitClashDetective.ViewModels.SearchSet;
using RevitClashDetective.Views.Checks;
using RevitClashDetective.Views.Filters;
using RevitClashDetective.Views.Navigator;

using Wpf.Ui;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Controls;

namespace RevitClashDetective.Views;

internal partial class MainWindow : IDisposable {
    private readonly IKernel _kernel;
    private readonly ClashDetectiveSession _session;
    private bool _disposed;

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
        _session = session ?? throw new ArgumentNullException(nameof(session));
        contentDialogService.SetDialogHost(_rootContentDialog);
        _rootNavigationView.SetPageProviderService(navigationViewPageProvider);
        _session.SearchSetPreviewRequested += OnSearchSetPreviewRequested;
        _session.SearchSetsRequested += OnSearchSetsRequested;
        _session.ReportRequested += OnReportRequested;
        _session.ChecksRequested += OnChecksRequested;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => {
            if(!_disposed) {
                _rootNavigationView.Navigate(typeof(NavigatorPage));
            }
        });
    }

    public override string PluginName => nameof(RevitClashDetective);

    public override string ProjectConfigName => nameof(MainWindow);

    private void OnReportRequested(object sender, ReportRequestedEventArgs e) {
        if(_disposed) {
            return;
        }
        _rootNavigationView.Navigate(typeof(NavigatorPage));
        _kernel.Get<NavigatorPageViewModel>().SelectReport(e.ReportName);
    }

    private void OnSearchSetPreviewRequested(object sender, SearchSetPreviewRequestedEventArgs e) {
        if(_disposed) {
            return;
        }
        var page = _kernel.Get<SearchSetPreviewPage>();
        page.DataContext = e.Preview;
        _rootNavigationView.Navigate(typeof(SearchSetPreviewPage));
    }

    private void OnSearchSetsRequested(object sender, EventArgs e) {
        if(!_disposed) {
            _rootNavigationView.Navigate(typeof(SearchSetsPage));
        }
    }

    private void OnChecksRequested(object sender, EventArgs e) {
        if(!_disposed) {
            _rootNavigationView.Navigate(typeof(ChecksPage));
        }
    }

    public void Dispose() {
        if(_disposed) {
            return;
        }

        _disposed = true;
        _session.SearchSetPreviewRequested -= OnSearchSetPreviewRequested;
        _session.SearchSetsRequested -= OnSearchSetsRequested;
        _session.ReportRequested -= OnReportRequested;
        _session.ChecksRequested -= OnChecksRequested;
        _kernel?.Dispose();
    }

    private void RootNavigationView_OnNavigated(NavigationView sender, NavigatedEventArgs e) {
        if(DataContext is not MainWindowViewModel viewModel) {
            return;
        }
        if(e.Page is SearchSetPreviewPage previewPage
           && previewPage.DataContext is SearchSetPreviewPageViewModel preview) {
            viewModel.SetSearchSetPreview(preview.Name);
        } else {
            viewModel.ClearSearchSetPreview();
        }
    }

    private void ButtonCancel_Click(object sender, RoutedEventArgs e) {
        Close();
    }

    private void MainWindow_OnClosed(object sender, EventArgs e) {
        Dispose();
    }
}

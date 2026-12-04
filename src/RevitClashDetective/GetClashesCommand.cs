using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Controls;

using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;

using Bim4Everyone.RevitFiltration.Controls;
using Bim4Everyone.RevitFiltration.Ninject;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.ProjectConfigs;
using dosymep.Bim4Everyone.SimpleServices;
using dosymep.SimpleServices;
using dosymep.WpfCore.Ninject;
using dosymep.WpfUI.Core.Ninject;

using Ninject;

using RevitClashDetective.Models;
using RevitClashDetective.Models.FilterModel;
using RevitClashDetective.Models.Filtration;
using RevitClashDetective.Models.GraphicView;
using RevitClashDetective.Models.Handlers;
using RevitClashDetective.Services;
using RevitClashDetective.ViewModels;
using RevitClashDetective.ViewModels.Checks;
using RevitClashDetective.ViewModels.SearchSet;
using RevitClashDetective.ViewModels.Navigator;
using RevitClashDetective.ViewModels.Navigator.ClashList;
using RevitClashDetective.Views;
using RevitClashDetective.Views.Navigator;

using ChecksPage = RevitClashDetective.Views.Checks.ChecksPage;
using SearchSetPreviewPage = RevitClashDetective.Views.Filters.SearchSetPreviewPage;
using SearchSetsPage = RevitClashDetective.Views.Filters.SearchSetsPage;

using Wpf.Ui;
using Wpf.Ui.Abstractions;

namespace RevitClashDetective;

[Transaction(TransactionMode.Manual)]
public class GetClashesCommand : BasePluginCommand {
    public GetClashesCommand() {
        PluginName = "Диспетчер коллизий";
    }

    protected override void Execute(UIApplication uiApplication) {
        IKernel kernel = uiApplication.CreatePlatformServices();
        BindRevitServices(kernel);
        BindConfigurations(kernel);
        BindPages(kernel);
        BindShell(kernel);

        kernel.Get<MainWindow>().Show();
    }

    private void BindRevitServices(IKernel kernel) {
        kernel.Bind<RevitRepository>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<RevitEventHandler>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<ParameterFilterProvider>()
            .ToSelf()
            .InSingletonScope();
        // initialize the clash view while the Revit command is active
        kernel.Get<RevitRepository>();
        kernel.Bind<IChecksRevitService>()
            .To<ChecksRevitService>()
            .InSingletonScope()
            .WithConstructorArgument("progressDialogFactory",
                c => c.Kernel.Get<MainWindowViewModel>().ProgressDialogFactory);
        kernel.Bind<ISearchSetsRevitService>()
            .To<SearchSetsRevitService>()
            .InSingletonScope();
        kernel.Bind<ClashDetectiveSession>()
            .ToSelf()
            .InSingletonScope();

        kernel.UseLogicalFilterFactory();
        kernel.UseLogicalFilterProviderFactory();
        kernel.UseFilterContextParser();
        kernel.Bind<DataProvider>()
            .ToMethod(c => new FilterDataProvider(c.Kernel.Get<RevitRepository>()).CreateDataProvider())
            .InSingletonScope();
        kernel.Bind<FilterContextsProvider>()
            .ToSelf()
            .InSingletonScope();
    }

    private void BindConfigurations(IKernel kernel) {
        kernel.Bind<FiltersConfig>()
            .ToMethod(c => {
                var repo = c.Kernel.Get<RevitRepository>();
                string path = Path.Combine(repo.GetObjectName(), repo.GetDocumentName());
                var localization = c.Kernel.Get<ILocalizationService>();
                return FiltersConfig.GetFiltersConfig(
                    path, repo.Doc, localization.GetLocalizedString("SearchSetsPage.Error.LegacyFormat"));
            });
        kernel.Bind<ChecksConfig>()
            .ToMethod(c => {
                var repo = c.Kernel.Get<RevitRepository>();
                string path = Path.Combine(repo.GetObjectName(), repo.GetDocumentName());
                return ChecksConfig.GetChecksConfig(path, repo.Doc);
            });
        kernel.Bind<SettingsConfig>()
            .ToMethod(c => SettingsConfig.GetSettingsConfig(c.Kernel.Get<IConfigSerializer>()))
            .InSingletonScope();
    }

    private void BindPages(IKernel kernel) {
        kernel.Bind<ClashPropertiesProvider>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<ClashListViewModel>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<NavigatorPageViewModel>()
            .ToSelf()
            .InSingletonScope()
            .WithConstructorArgument("openFileDialogService",
                c => c.Kernel.Get<MainWindowViewModel>().OpenFileDialogService)
            .WithConstructorArgument("saveFileDialogService",
                c => c.Kernel.Get<MainWindowViewModel>().SaveFileDialogService)
            .WithConstructorArgument("messageBoxService",
                c => c.Kernel.Get<MainWindowViewModel>().MessageBoxService)
            .WithConstructorArgument("reportName", (string) null);
        kernel.Bind<NavigatorPage>()
            .ToSelf()
            .InSingletonScope()
            .WithPropertyValue(nameof(Page.DataContext), c => c.Kernel.Get<NavigatorPageViewModel>());
        kernel.Bind<ChecksPageViewModel>()
            .ToSelf()
            .InSingletonScope()
            .WithConstructorArgument("openFileDialogService",
                c => c.Kernel.Get<MainWindowViewModel>().ChecksOpenFileDialogService)
            .WithConstructorArgument("saveFileDialogService",
                c => c.Kernel.Get<MainWindowViewModel>().ChecksSaveFileDialogService)
            .WithConstructorArgument("messageBoxService",
                c => c.Kernel.Get<MainWindowViewModel>().MessageBoxService);
        kernel.Bind<ChecksPage>()
            .ToSelf()
            .InSingletonScope()
            .WithPropertyValue(nameof(Page.DataContext), c => c.Kernel.Get<ChecksPageViewModel>());
        kernel.Bind<SearchSetsPageViewModel>()
            .ToSelf()
            .InSingletonScope()
            .WithConstructorArgument("openFileDialogService",
                c => c.Kernel.Get<MainWindowViewModel>().SearchSetsOpenFileDialogService)
            .WithConstructorArgument("saveFileDialogService",
                c => c.Kernel.Get<MainWindowViewModel>().SearchSetsSaveFileDialogService)
            .WithConstructorArgument("messageBoxService",
                c => c.Kernel.Get<MainWindowViewModel>().MessageBoxService);
        kernel.Bind<SearchSetsPage>()
            .ToSelf()
            .InSingletonScope()
            .WithPropertyValue(nameof(Page.DataContext), c => c.Kernel.Get<SearchSetsPageViewModel>());
        kernel.Bind<SearchSetPreviewPage>()
            .ToSelf()
            .InSingletonScope();
    }

    private void BindShell(IKernel kernel) {
        kernel.Bind<INavigationViewPageProvider>()
            .To<NavigationViewPageProvider>()
            .InSingletonScope();
        kernel.Bind<IContentDialogService>()
            .To<ContentDialogService>()
            .InSingletonScope();

        kernel.UseWpfUIThemeUpdater();
        kernel.BindMainWindow<MainWindowViewModel, MainWindow>();

        kernel.UseWpfOpenFileDialog<MainWindowViewModel>(
            filter: "NavisClashReport (*.xml)|*.xml|PluginClashReport (*.json)|*.json");
        kernel.UseWpfSaveFileDialog<MainWindowViewModel>();
        kernel.UseWpfUIMessageBox<MainWindowViewModel>();
        kernel.UseWpfUIProgressDialog<MainWindowViewModel>();

        string assemblyName = Assembly.GetExecutingAssembly().GetName().Name;
        kernel.UseWpfLocalization(
            $"/{assemblyName};component/assets/Localization/Language.xaml",
            CultureInfo.GetCultureInfo("ru-RU"));
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Controls;

using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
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
using RevitClashDetective.ViewModels.ClashDetective;
using RevitClashDetective.ViewModels.FilterCreatorViewModels;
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
public class RevitClashDetectiveCommand : BasePluginCommand {
    private static readonly Dictionary<Document, MainWindow> _openWindows =
        new(DocumentReferenceComparer.Instance);

    public RevitClashDetectiveCommand() {
        PluginName = "Диспетчер коллизий";
    }

    protected override void Execute(UIApplication uiApplication) {
        Document document = uiApplication.ActiveUIDocument.Document;
        ShowOrActivate(document, () => CreateWindow(uiApplication));
    }

    private static MainWindow ShowOrActivate(Document document, Func<MainWindow> windowFactory) {
        if(document is null) {
            throw new ArgumentNullException(nameof(document));
        }
        if(windowFactory is null) {
            throw new ArgumentNullException(nameof(windowFactory));
        }

        if(_openWindows.TryGetValue(document, out MainWindow existingWindow)) {
            existingWindow.Activate();
            return existingWindow;
        }

        MainWindow window = windowFactory();
        _openWindows.Add(document, window);
        window.Closed += (sender, args) => {
            if(_openWindows.TryGetValue(document, out MainWindow openWindow)
               && ReferenceEquals(openWindow, window)) {
                _openWindows.Remove(document);
            }
        };

        try {
            window.Show();
            return window;
        } catch {
            _openWindows.Remove(document);
            window.Dispose();
            throw;
        }
    }

    private MainWindow CreateWindow(UIApplication uiApplication) {
        IKernel kernel = uiApplication.CreatePlatformServices();
        try {
            ConfigureKernel(kernel);
            kernel.Get<ClashDetectiveSession>()
                .OwnOperations(kernel.Get<ModelessRevitOperations>());
        } catch {
            kernel.Dispose();
            throw;
        }

        return CreateShell(kernel);
    }

    private MainWindow CreateShell(IKernel kernel) {
        MainWindow window = null;
        try {
            window = kernel.Get<MainWindow>();
            window.DataContext = kernel.Get<MainWindowViewModel>();
            window.NavigateToNavigator();
            return window;
        } catch {
            if(window is null) {
                kernel.Dispose();
            } else {
                window.Dispose();
            }
            throw;
        }
    }

    private void ConfigureKernel(IKernel kernel) {
        kernel.Bind<RevitRepository>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<RevitEventHandler>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<ParameterFilterProvider>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<ModelessRevitOperations>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<IModelessRevitOperations>()
            .ToMethod(c => c.Kernel.Get<ModelessRevitOperations>());
        kernel.Bind<IChecksRevitService>()
            .To<ChecksRevitService>()
            .InSingletonScope();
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
        kernel.Bind<LegacyFilterConverter>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<FilterContextsProvider>()
            .ToSelf()
            .InSingletonScope();

        kernel.Bind<FiltersConfig>()
            .ToMethod(c => {
                var repo = c.Kernel.Get<RevitRepository>();
                string path = Path.Combine(repo.GetObjectName(), repo.GetDocumentName());
                return FiltersConfig.GetFiltersConfig(path, repo.Doc);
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

        kernel.Bind<ClashPropertiesProvider>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<ClashListViewModel>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<NavigatorViewModel>()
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
            .WithPropertyValue(nameof(Page.DataContext), c => c.Kernel.Get<NavigatorViewModel>());
        kernel.Bind<MainViewModel>()
            .ToSelf()
            .InSingletonScope()
            .WithConstructorArgument("openFileDialogService",
                c => c.Kernel.Get<MainWindowViewModel>().ChecksOpenFileDialogService)
            .WithConstructorArgument("saveFileDialogService",
                c => c.Kernel.Get<MainWindowViewModel>().ChecksSaveFileDialogService)
            .WithConstructorArgument("messageBoxService",
                c => c.Kernel.Get<MainWindowViewModel>().MessageBoxService)
            .WithConstructorArgument("checksConfig", (object) null);
        kernel.Bind<ChecksPage>()
            .ToSelf()
            .InSingletonScope()
            .WithPropertyValue(nameof(Page.DataContext), c => c.Kernel.Get<MainViewModel>());
        kernel.Bind<FiltersViewModel>()
            .ToSelf()
            .InSingletonScope()
            .WithConstructorArgument("openFileDialogService",
                c => c.Kernel.Get<MainWindowViewModel>().SearchSetsOpenFileDialogService)
            .WithConstructorArgument("saveFileDialogService",
                c => c.Kernel.Get<MainWindowViewModel>().SearchSetsSaveFileDialogService)
            .WithConstructorArgument("messageBoxService",
                c => c.Kernel.Get<MainWindowViewModel>().MessageBoxService)
            .WithConstructorArgument("config", (object) null)
            .WithConstructorArgument("dataProvider", (object) null)
            .WithConstructorArgument("legacyFilterConverter", (object) null);
        kernel.Bind<SearchSetsPage>()
            .ToSelf()
            .InSingletonScope()
            .WithPropertyValue(nameof(Page.DataContext), c => c.Kernel.Get<FiltersViewModel>());
        kernel.Bind<SearchSetPreviewPage>()
            .ToSelf()
            .InSingletonScope();

        kernel.Bind<Views.Common.EntityNameView>()
            .ToSelf()
            .InTransientScope();
        kernel.Bind<INavigationViewPageProvider>()
            .To<NavigationViewPageProvider>()
            .InSingletonScope();
        kernel.Bind<IContentDialogService>()
            .To<ContentDialogService>()
            .InSingletonScope();

        kernel.UseWpfUIThemeUpdater();
        kernel.Bind<MainWindowViewModel>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<MainWindow, IHasTheme, IHasLocalization>()
            .To<MainWindow>()
            .InSingletonScope();

        kernel.UseWpfOpenFileDialog<MainWindowViewModel>(
            filter: "NavisClashReport (*.xml)|*.xml|PluginClashReport (*.json)|*.json");
        kernel.UseWpfSaveFileDialog<MainWindowViewModel>();
        kernel.UseWpfUIMessageBox<MainWindowViewModel>();

        string assemblyName = Assembly.GetExecutingAssembly().GetName().Name;
        kernel.UseWpfLocalization(
            $"/{assemblyName};component/assets/Localization/Language.xaml",
            CultureInfo.GetCultureInfo("ru-RU"));
    }

    private sealed class DocumentReferenceComparer : IEqualityComparer<Document> {
        public static readonly DocumentReferenceComparer Instance = new();

        public bool Equals(Document x, Document y) {
            return ReferenceEquals(x, y);
        }

        public int GetHashCode(Document obj) {
            return RuntimeHelpers.GetHashCode(obj);
        }
    }
}

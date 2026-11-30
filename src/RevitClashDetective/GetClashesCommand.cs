using System.Globalization;
using System.IO;
using System.Reflection;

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
using RevitClashDetective.ViewModels.Navigator;
using RevitClashDetective.ViewModels.Navigator.ClashList;
using RevitClashDetective.Views.Navigator;

using Wpf.Ui;

namespace RevitClashDetective;
[Transaction(TransactionMode.Manual)]
public class GetClashesCommand : BasePluginCommand {
    public GetClashesCommand() {
        PluginName = "Навигатор";
    }

    protected override void Execute(UIApplication uiApplication) {
        ExecuteCommand(uiApplication, null);
    }

    /// <summary>
    /// Открывает навигатор
    /// </summary>
    /// <param name="uiApplication">Приложение Revit</param>
    /// <param name="reportName">Название отчета, который надо открыть, или null, чтобы открыть все отчеты</param>
    public void ExecuteCommand(UIApplication uiApplication, string reportName) {
        // ядро освобождается окном при закрытии
        IKernel kernel = uiApplication.CreatePlatformServices();
        kernel.Bind<RevitRepository>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<RevitEventHandler>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<ParameterFilterProvider>()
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
        kernel.Bind<FiltersConfig>()
            .ToMethod(c => {
                var repo = c.Kernel.Get<RevitRepository>();
                string path = Path.Combine(repo.GetObjectName(), repo.GetDocumentName());
                return FiltersConfig.GetFiltersConfig(path, repo.Doc);
            });
        kernel.Bind<FilterContextsProvider>()
            .ToSelf()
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
            .WithConstructorArgument("reportName", reportName);
        kernel.Bind<IContentDialogService>()
            .To<ContentDialogService>()
            .InSingletonScope();
        kernel.Bind<SettingsConfig>()
            .ToMethod(c => SettingsConfig.GetSettingsConfig(c.Kernel.Get<IConfigSerializer>()))
            .InSingletonScope();
        kernel.UseWpfOpenFileDialog<NavigatorViewModel>(
            filter: "NavisClashReport (*.xml)|*.xml|PluginClashReport (*.json)|*.json");
        kernel.UseWpfSaveFileDialog<NavigatorViewModel>();
        kernel.UseWpfUIMessageBox<NavigatorViewModel>();
        kernel.UseWpfUIThemeUpdater();

        kernel.Bind<NavigatorPage>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<IHasTheme, IHasLocalization, NavigatorWindow>()
            .To<NavigatorWindow>()
            .InSingletonScope();

        string assemblyName = Assembly.GetExecutingAssembly().GetName().Name;
        kernel.UseWpfLocalization(
            $"/{assemblyName};component/assets/Localization/Language.xaml",
            CultureInfo.GetCultureInfo("ru-RU"));

        // the view model's message box service needs the initialized window as its host
        var window = kernel.Get<NavigatorWindow>();
        var viewModel = kernel.Get<NavigatorViewModel>();
        viewModel.OpenFromClashDetector = reportName is not null;
        window.DataContext = viewModel;
        kernel.Get<NavigatorPage>().DataContext = viewModel;
        window.Show();
    }
}

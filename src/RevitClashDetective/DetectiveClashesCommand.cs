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
using dosymep.WpfCore.Ninject;
using dosymep.WpfUI.Core.Ninject;

using Ninject;

using RevitClashDetective.Models;
using RevitClashDetective.Models.FilterModel;
using RevitClashDetective.Models.Filtration;
using RevitClashDetective.Models.GraphicView;
using RevitClashDetective.Models.Handlers;
using RevitClashDetective.ViewModels.ClashDetective;
using RevitClashDetective.Views;
using RevitClashDetective.Views.Checks;

using Wpf.Ui;

using MainWindow = RevitClashDetective.Views.Checks.MainWindow;

namespace RevitClashDetective;

[Transaction(TransactionMode.Manual)]
public class DetectiveClashesCommand : BasePluginCommand {
    public DetectiveClashesCommand() {
        PluginName = "Поиск коллизий";
    }

    protected override void Execute(UIApplication uiApplication) {
        ExecuteCommand(uiApplication);
    }

    public void ExecuteCommand(UIApplication uiApplication) {
        using var kernel = uiApplication.CreatePlatformServices();
        kernel.Bind<RevitRepository>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<RevitEventHandler>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<ParameterFilterProvider>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<IContentDialogService>()
            .To<ContentDialogService>()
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
                string path = GetConfigPath(repo);
                return FiltersConfig.GetFiltersConfig(path, repo.Doc);
            });
        kernel.Bind<ChecksConfig>()
            .ToMethod(c => {
                var repo = c.Kernel.Get<RevitRepository>();
                string path = GetConfigPath(repo);
                return ChecksConfig.GetChecksConfig(path, repo.Doc);
            });
        kernel.Bind<SettingsConfig>()
            .ToMethod(c => SettingsConfig.GetSettingsConfig(c.Kernel.Get<IConfigSerializer>()));

        kernel.Bind<Views.Common.EntityNameView>()
            .ToSelf()
            .InTransientScope();

        kernel.BindMainWindow<MainViewModel, MainWindow>();
        kernel.Rebind<MainViewModel>()
            .ToSelf()
            .InSingletonScope()
            .WithConstructorArgument("operations", (object) null)
            .WithConstructorArgument("session", (object) null)
            .WithConstructorArgument("checksRevitService", (object) null);
        kernel.UseWpfOpenFileDialog<MainViewModel>()
            .UseWpfSaveFileDialog<MainViewModel>()
            .UseWpfUIMessageBox<MainViewModel>();

        kernel.UseWpfUIThemeUpdater();
        string assemblyName = Assembly.GetExecutingAssembly().GetName().Name;
        kernel.UseWpfLocalization(
            $"/{assemblyName};component/assets/Localization/Language.xaml",
            CultureInfo.GetCultureInfo("ru-RU"));

        Notification(kernel.Get<MainWindow>());
    }

    private string GetConfigPath(RevitRepository revitRepository) {
        return Path.Combine(revitRepository.GetObjectName(), revitRepository.GetDocumentName());
    }
}

using System.Globalization;
using System.Reflection;

using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;

using Bim4Everyone.RevitFiltration;
using Bim4Everyone.RevitFiltration.Controls;
using Bim4Everyone.RevitFiltration.Ninject;

using dosymep.Bim4Everyone.SimpleServices;
using dosymep.SimpleServices;
using dosymep.WpfCore.Ninject;
using dosymep.WpfUI.Core.Ninject;

using Ninject;

using RevitClashDetective.Models.GraphicView;
using RevitClashDetective.Models.Handlers;

using RevitOpeningPlacement.Models;
using RevitOpeningPlacement.Models.Configs;
using RevitOpeningPlacement.Services;
using RevitOpeningPlacement.Services.Utils;

namespace RevitOpeningPlacement;
[Transaction(TransactionMode.Manual)]
internal class PlaceOpeningTasksBySelectionCmd : PlaceOpeningTasksCmd {
    public PlaceOpeningTasksBySelectionCmd() {
        PluginName = "Создать задания по выбранным элементам";
    }


    protected override void Execute(UIApplication uiApplication) {
        using var kernel = uiApplication.CreatePlatformServices();
        kernel.Bind<IDocTypesProvider>()
            .ToMethod(c => {
                return new DocTypesProvider(new DocTypeEnum[] { DocTypeEnum.AR, DocTypeEnum.KR });
            })
            .InSingletonScope();
        kernel.Bind<IRevitLinkTypesSetter>()
            .To<DocTypeLoadedLinksSetter>()
            .InTransientScope();
        kernel.Bind<IDocTypesHandler>()
            .To<DocTypesHandler>()
            .InSingletonScope();
        kernel.Bind<RevitRepository>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<IFamilyGeometryProvider>()
            .To<FamilyGeometryProvider>()
            .InSingletonScope();
        kernel.Bind<RevitClashDetective.Models.RevitRepository>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<RevitEventHandler>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<ParameterFilterProvider>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<ISolidProviderUtils>()
            .To<SolidProviderUtils>()
            .InSingletonScope();
        kernel.Bind<OpeningConfig>()
            .ToMethod(c => OpeningConfig.GetOpeningConfig(uiApplication.ActiveUIDocument.Document));

        kernel.UseLogicalFilterFactory();
        kernel.UseFilterContextParser();

        kernel.UseWpfUIThemeUpdater();
        kernel.UseWpfWindowsTheme();
        kernel.Bind<IHasTheme>().To<HasTheme>().InSingletonScope();
        kernel.Bind<IHasLocalization>().To<HasLocalization>().InSingletonScope();
        kernel.UseWpfUIProgressDialog();
        kernel.UseWpfUIMessageBox();
        kernel.UseWpfUIProgressDialog<ProgressDialogProxy>();
        kernel.Bind<ProgressDialogProxy>().ToSelf().InSingletonScope();
        string assemblyName = Assembly.GetExecutingAssembly().GetName().Name;
        kernel.UseWpfLocalization($"/{assemblyName};component/assets/localization/Language.xaml",
            CultureInfo.GetCultureInfo("ru-RU"));

        kernel.Get<IRevitLinkTypesSetter>().SetRevitLinkTypes();

        var revitRepository = kernel.Get<RevitRepository>();
        var selectedMepElements = revitRepository
            .PickMepElements(OpeningConfig.GetOpeningConfig(revitRepository.Doc).Categories);
        if(selectedMepElements.Length == 0) {
            return;
        }

        PlaceOpeningTasks(kernel, selectedMepElements);
    }
}

using System;
using System.Globalization;
using System.Reflection;
using System.Windows;

using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.ProjectConfigs;
using dosymep.Bim4Everyone.SimpleServices;
using dosymep.SimpleServices;
using dosymep.WpfCore.Ninject;
using dosymep.WpfUI.Core.Ninject;

using Ninject;

using RevitRoomExtrusion.Models;
using RevitRoomExtrusion.ViewModels;
using RevitRoomExtrusion.Views;


namespace RevitRoomExtrusion;
[Transaction(TransactionMode.Manual)]
public class RevitRoomExtrusionCommand : BasePluginCommand {
    public RevitRoomExtrusionCommand() {
        PluginName = "Выдавить помещения";
    }

    protected override void Execute(UIApplication uiApplication) {
        var kernel = uiApplication.CreatePlatformServices();
        bool reportOpen = false;
        try {
            var report = Run(kernel);
            if(report != null) {
                report.Closed += (_, _) => kernel.Dispose();
                report.Show();
                reportOpen = true;
            }
        } finally {
            if(!reportOpen) {
                kernel.Dispose();
            }
        }
    }

    // Выполняет построение и готовит немодальный отчёт по исходному выбору.
    private ErrorWindow Run(IKernel kernel) {

        // Используем сервис обновления тем для WinUI
        kernel.UseWpfUIThemeUpdater();
        kernel.UseWpfUIMessageBox();

        kernel.Bind<RevitRepository>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<RoomChecker>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<FamilyLoadOptions>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<FamilyPathFinder>()
            .ToSelf()
            .InSingletonScope();
        kernel.Bind<RoomSelectionHandler>().ToSelf().InSingletonScope();

        // Настройка конфигурации плагина
        kernel.Bind<PluginConfig>()
            .ToMethod(c => PluginConfig.GetPluginConfig(c.Kernel.Get<IConfigSerializer>()));

        // Настройка запуска окон
        kernel.BindMainWindow<MainViewModel, MainWindow>();

        // Настройка локализации,
        // получение имени сборки откуда брать текст
        string assemblyName = Assembly.GetExecutingAssembly().GetName().Name;

        // Настройка локализации,
        // установка дефолтной локализации "ru-RU"
        kernel.UseWpfLocalization(
            $"/{assemblyName};component/assets/localization/Language.xaml",
            CultureInfo.GetCultureInfo("ru-RU"));

        var messageBoxService = kernel.Get<IMessageBoxService>();
        var localizationService = kernel.Get<ILocalizationService>();

        // Проверка существования шаблона семейства
        var pathFinder = kernel.Get<FamilyPathFinder>();
        if(!pathFinder.CheckFamilyTemplatePath(out string path, out string fam)) {
            messageBoxService.Show(
                localizationService.GetLocalizedString("Common.ConfigErrorNoFamily", fam, path),
                localizationService.GetLocalizedString("Common.ConfigErrorMessageTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Exclamation);
            throw new OperationCanceledException();
        }

        var rooms = kernel.Get<RevitRepository>().GetSelectedRooms();
        if(rooms.Count == 0) {
            string stringMessegeBody = localizationService.GetLocalizedString("Command.MessegeBody");
            string stringMessegeTitle = localizationService.GetLocalizedString("Command.MessegeTitle");
            messageBoxService.Show(
                stringMessegeBody, stringMessegeTitle, MessageBoxButton.OK, MessageBoxImage.Exclamation);
            throw new OperationCanceledException();
        }
        var window = kernel.Get<MainWindow>();
        bool? accepted = window.ShowDialog();
        if(accepted != true) {
            Notification(accepted);
            return null;
        }

        var settings = (MainViewModel) window.DataContext;
        var instanceManager = kernel.Get<InstanceManager>();
        var buildWarnings = pathFinder.WithTemporaryTemplate(templatePath => instanceManager.CreateInstances(
            rooms, settings.ExtrusionFamilyName, Convert.ToDouble(settings.ExtrusionHeightMm),
            settings.IsJoinExtrusionChecked, templatePath));
        var warnings = kernel.Get<RoomChecker>().GetWarnings(rooms, buildWarnings);
        if(warnings.Count == 0) {
            Notification(true);
            return null;
        }
        var reportModel = kernel.Get<ErrorViewModel>();
        reportModel.Load(warnings);
        var report = kernel.Get<ErrorWindow>();
        report.DataContext = reportModel;
        return report;
    }
}

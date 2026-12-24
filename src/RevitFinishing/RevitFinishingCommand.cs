using System.Globalization;
using System.Reflection;

using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.ProjectConfigs;
using dosymep.Bim4Everyone.SimpleServices;
using dosymep.WpfCore.Ninject;
using dosymep.WpfUI.Core.Ninject;

using Ninject;

using RevitFinishing.Models;
using RevitFinishing.Models.Finishing;
using RevitFinishing.Services;
using RevitFinishing.ViewModels;
using RevitFinishing.Views;

namespace RevitFinishing;

/// <summary>
/// Класс команды Revit плагина.
/// </summary>
/// <remarks>
/// В данном классе должна быть инициализация контейнера плагина и указание названия команды.
/// </remarks>
[Transaction(TransactionMode.Manual)]
public class RevitFinishingCommand : BasePluginCommand {
    /// <summary>
    /// Инициализирует команду плагина.
    /// </summary>
    public RevitFinishingCommand() {
        PluginName = "Рассчитать отделку";
    }

    /// <summary>
    /// Метод выполнения основного кода плагина.
    /// </summary>
    /// <param name="uiApplication">Интерфейс взаимодействия с Revit.</param>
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

    // Оставляет сервисы и обработчик выделения доступными до закрытия отчёта.
    private ErrorsWindow Run(IKernel kernel) {
        ConfigureServices(kernel);
        var window = kernel.Get<MainWindow>();
        var model = (MainViewModel) window.DataContext;
        bool? result = window.ShowDialog();
        if(result != true) {
            Notification(result);
            return null;
        }

        if(!model.Errors.HasItems && !model.Warnings.HasItems) {
            if(model.IsCalculated) {
                Notification(true);
            }

            return null;
        }

        var service = kernel.Get<ErrorWindowService>();
        return service.CreateWindow(model.Errors, model.Warnings, model.IsCalculated);
    }

    // Регистрирует сервисы команды и обоих окон.
    private static void ConfigureServices(IKernel kernel) {
        // Настройка доступа к Revit
        kernel
            .Bind<RevitRepository>()
            .ToSelf()
            .InSingletonScope();

        kernel
            .Bind<ErrorWindowService>()
            .ToSelf()
            .InSingletonScope();

        kernel
            .Bind<ReportSelectionHandler>()
            .ToSelf()
            .InSingletonScope();

        kernel
            .Bind<ProjectValidationService>()
            .ToSelf()
            .InSingletonScope();

        kernel
            .Bind<FinishingValidationService>()
            .ToSelf()
            .InSingletonScope();

        kernel
            .Bind<ParamCalculationService>()
            .ToSelf()
            .InSingletonScope();

        kernel
            .Bind<FinishingFloorFactory>()
            .ToSelf()
            .InSingletonScope();

        kernel
            .Bind<FinishingWallFactory>()
            .ToSelf()
            .InSingletonScope();

        kernel
            .Bind<FinishingCeilingFactory>()
            .ToSelf()
            .InSingletonScope();

        kernel
            .Bind<FinishingBaseboardFactory>()
            .ToSelf()
            .InSingletonScope();

        kernel
            .Bind<FinishingInProject>()
            .ToSelf()
            .InSingletonScope();

        // Настройка конфигурации плагина
        kernel
            .Bind<PluginConfig>()
            .ToMethod(c => PluginConfig.GetPluginConfig(c.Kernel.Get<IConfigSerializer>()));

        // Используем сервис обновления тем для WinUI
        kernel.UseWpfUIThemeUpdater();

        // Настройка запуска окна
        kernel.BindMainWindow<MainViewModel, MainWindow>();
        kernel
            .Bind<ErrorsWindow>()
            .ToSelf();

        // Настройка локализации,
        // получение имени сборки откуда брать текст
        string assemblyName = Assembly
            .GetExecutingAssembly()
            .GetName().Name;

        // Настройка локализации,
        // установка дефолтной локализации "ru-RU"
        kernel.UseWpfLocalization(
            $"/{assemblyName};component/assets/localization/language.xaml",
            CultureInfo.GetCultureInfo("ru-RU"));
    }
}

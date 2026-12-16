using System.Globalization;
using System.Reflection;

using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.SimpleServices;
using dosymep.SimpleServices;
using dosymep.WpfCore.Ninject;
using dosymep.WpfUI.Core.Ninject;

using Ninject;

using RevitAirCalc.Models;
using RevitAirCalc.ViewModels;
using RevitAirCalc.Views;

namespace RevitAirCalc;

[Transaction(TransactionMode.Manual)]
public class RevitAirCalcCommand : BasePluginCommand {
    /// <summary>
    /// Инициализирует команду и задаёт имя плагина для сервисов платформы.
    /// </summary>
    public RevitAirCalcCommand() {
        PluginName = nameof(RevitAirCalc);
    }

    /// <summary>
    /// Проверяет выделение, рассчитывает систему и открывает немодальный отчёт. Ресурсы сеанса освобождаются при закрытии окна.
    /// </summary>
    /// <param name="uiApplication">Контекст Revit с активным документом и выделением.</param>
    protected override void Execute(UIApplication uiApplication) {
        IKernel kernel = uiApplication.CreatePlatformServices();
        bool shown = false;
        try {
            kernel.Bind<RevitRepository>().ToSelf().InSingletonScope();
            kernel.Bind<RevitNavigationService>()
                .ToMethod(context => new RevitNavigationService(context.Kernel.Get<RevitRepository>()))
                .InSingletonScope();
            kernel.UseWpfUIThemeUpdater();
            kernel.UseWpfUIMessageBox<MainViewModel>();
            kernel.UseWpfLocalization(
                $"/{Assembly.GetExecutingAssembly().GetName().Name};component/assets/localization/language.xaml",
                CultureInfo.GetCultureInfo("ru-RU"));
            kernel.BindMainWindow<MainViewModel, MainWindow>();
            var localization = kernel.Get<ILocalizationService>();
            string title = localization.GetLocalizedString("Report.Title");
            UIDocument? document = uiApplication.ActiveUIDocument;
            var selected = document?.Selection.GetElementIds();
            if(document is null || document.Document.IsFamilyDocument || selected?.Count != 1
                || document.Document.GetElement(selected.First()) is not MechanicalSystem system) {
                TaskDialog.Show(title, localization.GetLocalizedString("Report.SelectSystem"));
                return;
            }

            CalculationReport report;
            try {
                report = kernel.Get<AerodynamicsCalculator>().Calculate(system.Id, title);
            } catch(ReportException exception) {
                TaskDialog.Show(title, localization.GetLocalizedString("Report." + exception.ResourceKey));
                return;
            }

            var window = kernel.Get<MainWindow>();
            var viewModel = (MainViewModel) window.DataContext;
            viewModel.SetReport(report, window.HostLanguage);
            window.LanguageChanged += viewModel.RefreshLanguage;
            window.Show();
            window.Closed += (_, _) => {
                window.LanguageChanged -= viewModel.RefreshLanguage;
                kernel.Dispose();
            };
            shown = true;
        } finally {
            if(!shown) {
                kernel.Dispose();
            }
        }
    }
}

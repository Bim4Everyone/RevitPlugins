using System;
using System.Globalization;
using System.Windows;

using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.SimpleServices;
using dosymep.WpfCore.Ninject;
using dosymep.WpfUI.Core.Ninject;

using Ninject;

using RevitSpatialDiagnostics.Models;
using RevitSpatialDiagnostics.Services;
using RevitSpatialDiagnostics.Services.Graphics;
using RevitSpatialDiagnostics.Services.Visibility;
using RevitSpatialDiagnostics.ViewModels;
using RevitSpatialDiagnostics.Views;

namespace RevitSpatialDiagnostics;

/// <summary>Открывает одно немодальное окно диагностики.</summary>
[Transaction(TransactionMode.Manual)]
public class RevitSpatialDiagnosticsCommand : BasePluginCommand {
    private static MainWindow? _window;
    private static IKernel? _kernel;
    private static PlanSession? _session;

    /// <summary>Задаёт название команды для журнала платформы.</summary>
    public RevitSpatialDiagnosticsCommand() {
        PluginName = "Диагностика помещений";
    }

    /// <inheritdoc />
    protected override void Execute(UIApplication uiApplication) {
        if(_window != null) {
            if(_window.WindowState == WindowState.Minimized) {
                _window.WindowState = WindowState.Normal;
            }

            _window.Activate();
            return;
        }

        _kernel = uiApplication.CreatePlatformServices();
        try {
            ConfigureServices(_kernel);
            _window = _kernel.Get<MainWindow>();
            _window.Closed += OnWindowClosed;
            _window.Show();
            _session = _kernel.Get<PlanSession>();
            _session.Start(uiApplication, _window);
        } catch {
            ReleaseWindow();
            throw;
        }
    }

    // Подключает источник данных и штатные службы оформления на весь срок жизни окна.
    private static void ConfigureServices(IKernel kernel) {
        kernel
            .Bind<RevitRepository>()
            .ToSelf()
            .InSingletonScope();
        kernel
            .Bind<IDiagnosticsSource>()
            .To<RoomDiagnosticsSource>()
            .InSingletonScope();
        kernel
            .Bind<IRoomVisibilityInspector>()
            .To<RoomVisibilityInspector>();
        kernel
            .Bind<PlanCatalog>()
            .ToSelf();
        kernel
            .Bind<PlanNavigation>()
            .ToSelf();
        kernel
            .Bind<PlanGraphicsServer>()
            .ToSelf();
        kernel
            .Bind<PlanHalftone>()
            .ToSelf();
        kernel
            .Bind<PlanDisplay>()
            .ToSelf();
        kernel
            .Bind<PlanSession>()
            .ToSelf();
        kernel
            .Bind<DiagnosticsSnapshot>()
            .ToMethod(context => context.Kernel
                .Get<IDiagnosticsSource>()
                .Read())
            .InSingletonScope();
        kernel.UseWpfUIThemeUpdater();
        kernel.BindMainWindow<MainViewModel, MainWindow>();
        string assemblyName = typeof(MainWindow).Assembly.GetName().Name;
        kernel.UseWpfLocalization(
            $"/{assemblyName};component/assets/localization/language.xaml",
            CultureInfo.GetCultureInfo("ru-RU"));
    }

    // Завершает сеанс после закрытия через заголовок или нижнюю кнопку.
    private static void OnWindowClosed(object? sender, EventArgs e) {
        ReleaseWindow();
    }

    // Снимает подписку и освобождает контейнер также при ошибке открытия.
    private static void ReleaseWindow() {
        if(_window != null) {
            _window.Closed -= OnWindowClosed;
            _window = null;
        }

        _session?.Stop();
        _session = null;
        var kernel = _kernel;
        _kernel = null;
        kernel?.Dispose();
    }
}

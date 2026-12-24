using Ninject;
using Ninject.Syntax;

using RevitFinishing.ViewModels.Notices;
using RevitFinishing.Views;

namespace RevitFinishing.Services;

internal class ErrorWindowService(IResolutionRoot resolutionRoot) {
    private readonly IResolutionRoot _resolutionRoot = resolutionRoot;

    /// <summary>Готовит одно окно для обоих разделов после завершения команды расчёта.</summary>
    public ErrorsWindow CreateWindow(ErrorsViewModel errors, WarningsViewModel warnings, bool isCalculated) {
        var selection = _resolutionRoot.Get<ReportSelectionHandler>();
        var window = _resolutionRoot.Get<ErrorsWindow>();
        window.DataContext = new ReportViewModel(errors, warnings, isCalculated, selection);
        return window;
    }
}

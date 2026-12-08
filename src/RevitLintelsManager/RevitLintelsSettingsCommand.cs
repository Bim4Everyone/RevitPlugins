using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.SimpleServices;

using Ninject;

using RevitLintelsManager.Services;
using RevitLintelsManager.Services.Session;
using RevitLintelsManager.Services.Settings;

namespace RevitLintelsManager;

[Transaction(TransactionMode.Manual)]
internal class RevitLintelsSettingsCommand : BasePluginCommand {
    /// <summary>Создаёт самостоятельную команду настроек.</summary>
    public RevitLintelsSettingsCommand() {
        PluginName = nameof(RevitLintelsManager);
    }

    /// <summary>Открывает настройки модально с отдельным контейнером.</summary>
    protected override void Execute(UIApplication uiApplication) {
        if(!ManagerSessionRegistration.TryShowSettings(uiApplication)) {
            ShowSettings(uiApplication);
        }
    }

    /// <summary>Открывает окно настроек в сборке, владеющей его WPF-ресурсами.</summary>
    internal static void ShowSettings(UIApplication uiApplication) {
        using IKernel kernel = uiApplication.CreatePlatformServices();
        RevitLintelsManagerCommand.ConfigureDependencies(kernel);
        RevitLintelsManagerCommand.ConfigureSettingsDependencies(kernel);
        SettingsPlatformServices.ShowSettingsWindow(kernel);
    }
}

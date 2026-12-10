using System;
using System.IO.Packaging;
using System.Reflection;
using System.Windows;

using Autodesk.Revit.UI;

using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Services.Session;

/// <summary>Удерживает единственную сессию и её WPF-ресурсы при загрузке копий плагина.</summary>
internal sealed class ManagerSessionRegistration : IDisposable {
    private static readonly Assembly _assembly = typeof(ManagerSessionRegistration).Assembly;
    private static readonly string _assemblyName = _assembly.GetName().Name;
    private readonly Tuple<Action, Action<UIApplication>> _commands;
    private Action _activate;
    private AssemblyLoadEventHandler _updateResources;

    // Сохраняет команды открытой сборки для повторного запуска в том же AppDomain.
    private ManagerSessionRegistration() {
        _commands = Tuple.Create(Activate, RevitLintelsSettingsCommand.ShowSettings);
    }

    /// <summary>Освобождает подписку и резервирование, принадлежащие этой сессии.</summary>
    public void Dispose() {
        var domain = AppDomain.CurrentDomain;
        domain.AssemblyLoad -= OnAssemblyLoaded;
        _activate = null;
        if(ReferenceEquals(domain.GetData(PluginConfig.SystemPluginConfig.ManagerSessionKey), _commands)) {
            domain.SetData(PluginConfig.SystemPluginConfig.ManagerSessionKey, null);
        }
    }

    /// <summary>Резервирует сессию на UI-потоке Revit или активирует уже открытый менеджер.</summary>
    public static ManagerSessionRegistration RegisterOrActivate() {
        var domain = AppDomain.CurrentDomain;
        if(domain.GetData(PluginConfig.SystemPluginConfig.ManagerSessionKey) is Tuple<Action, Action<UIApplication>> commands) {
            commands.Item1();
            return null;
        }

        var registration = new ManagerSessionRegistration();
        domain.SetData(PluginConfig.SystemPluginConfig.ManagerSessionKey, registration._commands);
        return registration;
    }

    /// <summary>Открывает настройки из сборки, которой принадлежат ресурсы открытого менеджера.</summary>
    public static bool TryShowSettings(UIApplication application) {
        if(AppDomain.CurrentDomain.GetData(PluginConfig.SystemPluginConfig.ManagerSessionKey) is not
           Tuple<Action, Action<UIApplication>> commands) {
            return false;
        }

        commands.Item2(application);
        return true;
    }

    /// <summary>Закрепляет ресурсы сборки до создания окна и до освобождения сессии.</summary>
    public void KeepWindowResources(Func<string, string> localize) {
        // Первый запрос подключает обработчик AssemblyLoad самого WPF до нашей подписки.
        var viewUri = new Uri($"/{_assemblyName};component/views/managerwindow.xaml", UriKind.Relative);
        using var stream = Application.GetResourceStream(viewUri)?.Stream;
        if(stream is null) {
            throw new InvalidOperationException(localize("Manager.WindowResourcesUnavailable"));
        }

        _updateResources = GetResourceUpdater(localize);
        var domain = AppDomain.CurrentDomain;
        _updateResources(domain, new AssemblyLoadEventArgs(_assembly));
        domain.AssemblyLoad += OnAssemblyLoaded;
    }

    /// <summary>Подключает активацию после успешного запуска менеджера.</summary>
    public void SetActivation(Action activate) {
        _activate = activate;
    }

    // Возвращает штатный обработчик .NET Framework WPF, меняющий сборку в кэше pack URI.
    private static AssemblyLoadEventHandler GetResourceUpdater(Func<string, string> localize) {
        var getPackage = typeof(Application).GetMethod(
            "GetResourcePackage",
            BindingFlags.NonPublic | BindingFlags.Static);
        var packageUri = PackUriHelper.GetPackageUri(new Uri("pack://application:,,,/"));
        object package = getPackage?.Invoke(null, new object[] { packageUri });
        var update = package?.GetType()
            .GetMethod(
                "OnAssemblyLoadEventHandler",
                BindingFlags.NonPublic | BindingFlags.Instance);
        if(update is null) {
            throw new InvalidOperationException(localize("Manager.WindowResourceCacheUnavailable"));
        }

        return (AssemblyLoadEventHandler) Delegate.CreateDelegate(typeof(AssemblyLoadEventHandler), package, update);
    }

    // После загрузки дубликата возвращает в кэш WPF сборку уже открытого окна.
    private void OnAssemblyLoaded(object sender, AssemblyLoadEventArgs args) {
        var loaded = args.LoadedAssembly;
        if(!loaded.ReflectionOnly
           && !ReferenceEquals(loaded, _assembly)
           && string.Equals(loaded.GetName().Name, _assemblyName, StringComparison.OrdinalIgnoreCase)) {
            _updateResources(sender, new AssemblyLoadEventArgs(_assembly));
        }
    }

    // Пропускает повторный вызов до передачи окна в запущенную сессию.
    private void Activate() {
        _activate?.Invoke();
    }
}

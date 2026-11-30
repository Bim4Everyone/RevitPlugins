using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;

using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.ProjectConfigs;
using dosymep.Bim4Everyone.SimpleServices;
using dosymep.SimpleServices;
using dosymep.WpfCore.Ninject;
using dosymep.WpfUI.Core.Ninject;
using dosymep.WpfUI.Core.SimpleServices;

using Ninject;

using pyRevitLabs.Json;

using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Models.Rules;
using RevitLintelsManager.Models.Settings;
using RevitLintelsManager.Services;
using RevitLintelsManager.ViewModels;
using RevitLintelsManager.Views;

using Wpf.Ui.Abstractions;

namespace RevitLintelsManager;

[Transaction(TransactionMode.Manual)]
public class RevitLintelsManagerCommand : BasePluginCommand {
    /// <summary>Создаёт основную команду менеджера.</summary>
    public RevitLintelsManagerCommand() {
        PluginName = "Менеджер перемычек";
    }

    /// <summary>Проверяет настройки и передаёт владение контейнером немодальной сессии.</summary>
    protected override void Execute(UIApplication uiApplication) {
        var registration = ManagerSessionRegistration.RegisterOrActivate();
        if(registration is null) {
            return;
        }
        IKernel kernel = null;
        try {
            registration.KeepWindowResources();
            kernel = uiApplication.CreatePlatformServices();
            ConfigureDependencies(kernel);
            var messages = kernel.Get<WpfUIMessageBoxService>();
            var localization = kernel.Get<ILocalizationService>();
            if(uiApplication.ActiveUIDocument is null || uiApplication.ActiveUIDocument.Document.IsFamilyDocument) {
                ShowSettingsWarning(messages, localization, new[] { "Manager.Validation.ProjectRequired" });
                return;
            }
            var settings = kernel.Get<IPluginConfigRepository>().LoadSettings();
            var resolver = kernel.Get<ILintelManagerConfigResolver>();
            var config = resolver.BuildLintelManagerConfig(settings);
            var errors = kernel.Get<ILintelManagerConfigValidator>().ValidateDetailed(config);
            if(errors.Count > 0) {
                ShowSettingsWarning(messages, localization, errors);
                return;
            }
            var snapshot = resolver.CreateSnapshot(config);
            var state = kernel.Get<IManagerScopeReader>().CaptureInitialState(snapshot);
            kernel.Get<ISettingsCatalog>().ReleaseCatalogs();
            ConfigureSessionDependencies(kernel, state);
            var session = kernel.Get<IManagerSession>();
            var logger = kernel.Get<ILoggerService>();
            session.Released += registration.Dispose;
            session.Start(kernel, exception => ReportStartupFailure(logger, messages, localization, exception));
            registration.SetActivation(session.Activate);
            registration = null;
            kernel = null;
        } catch(OperationCanceledException) {
            // Закрытие при запуске не требует сообщения об ошибке.
        } catch(Exception exception) {
            if(kernel is null) {
                throw;
            }
            ReportStartupFailure(kernel.Get<ILoggerService>(), kernel.Get<WpfUIMessageBoxService>(),
                kernel.Get<ILocalizationService>(), exception);
        } finally {
            try {
                kernel?.Dispose();
            } finally {
                registration?.Dispose();
            }
        }
    }

    // Сохраняет штатное сообщение команды и для отложенного открытия окна.
    private static void ReportStartupFailure(ILoggerService logger, IMessageBoxService messages,
        ILocalizationService localization, Exception exception) {
        logger.Warning(exception, "Ошибка запуска менеджера перемычек.");
        string message = IsInvalidSettingsJson(exception)
            ? "Manager.Validation.InvalidSettingsJson" : "Manager.StartFailed";
        ShowSettingsWarning(messages, localization, new[] { message });
    }

    // Распознаёт ошибку десериализации и при обёртке исключения контейнером DI.
    private static bool IsInvalidSettingsJson(Exception exception) {
        for(var cause = exception; cause is not null; cause = cause.InnerException) {
            if(cause is JsonException) {
                return true;
            }
        }
        return false;
    }

    // Регистрирует только общие используемые зависимости; главное окно выбирает вызывающая команда.
    internal static void ConfigureDependencies(IKernel kernel) {
        SettingsPlatformServices.Configure(kernel);
        kernel.Bind<RevitRepository>().ToSelf().InSingletonScope();
        kernel.Bind<ISettingsCatalog>().To<SettingsCatalog>().InSingletonScope();
        kernel.Bind<IManagerScopeReader>().To<ManagerScopeReader>().InSingletonScope();
        kernel.Bind<IProjectSnapshotReader>().To<ProjectSnapshotReader>().InSingletonScope();
        kernel.Bind<ILintelFamilyFactsReader>().To<LintelFamilyFactsReader>().InSingletonScope();
        kernel.Bind<ILintelLockReader>().To<LintelLockReader>().InSingletonScope();
        kernel.Bind<IPlacementGeometryReader>().To<PlacementGeometryReader>().InSingletonScope();
        kernel.Bind<IAboveOpeningAnalyzer>().To<AboveOpeningAnalyzer>().InSingletonScope();
        kernel.Bind<ISideBearingAnalyzer>().To<SideBearingAnalyzer>().InSingletonScope();
        kernel.Bind<ILintelCalculationService>().To<LintelCalculationService>().InSingletonScope();
        kernel.Bind<IManagerAnalysisService>().To<ManagerAnalysisService>().InSingletonScope();
        kernel.Bind<IManagerProcessingService>().To<ManagerProcessingService>().InSingletonScope();
        kernel.Bind<ILintelInstallationService>().To<LintelInstallationService>().InSingletonScope();
        kernel.Bind<ILintelCorrectionService>().To<LintelCorrectionService>().InSingletonScope();
        kernel.Bind<IProcessingConfirmation>().To<ProcessingConfirmation>().InSingletonScope();
        kernel.Bind<IManagerViewService>().To<ManagerViewService>().InSingletonScope();
        kernel.Bind<IManagerNavigationService>().To<ManagerNavigationService>().InSingletonScope();
        kernel.Bind<Func<Document, IGeometryReadContext>>().ToMethod(_ => document => new GeometryReadContext(document));
        kernel.Bind<IParamService>().To<ParamService>().InSingletonScope();
        kernel.Bind<PluginConfig>()
            .ToMethod(context => PluginConfig.GetPluginConfig(context.Kernel.Get<IConfigSerializer>()))
            .InSingletonScope();
        kernel.Bind<SystemPluginConfig>().ToSelf().InSingletonScope();
        kernel.Bind<ILintelConfigRuleStorage>().To<LintelConfigRuleStorage>().InSingletonScope();
        kernel.Bind<ILintelConfigRuleSerializer>().To<LintelConfigRuleSerializer>().InSingletonScope();
        kernel.Bind<ILintelConfigRuleResolver>().To<LintelConfigRuleResolver>().InSingletonScope();
        kernel.Bind<IPluginConfigRepository>().To<PluginConfigRepository>().InSingletonScope();
        kernel.Bind<ILintelManagerConfigResolver>().To<LintelManagerConfigResolver>().InSingletonScope();
        kernel.Bind<ILintelManagerConfigValidator>().To<LintelManagerConfigValidator>().InSingletonScope();
        kernel.Bind<ISettingsCommandFactory>().To<SettingsCommandFactory>().InSingletonScope();
        string assemblyName = Assembly.GetExecutingAssembly().GetName().Name;
        kernel.UseWpfLocalization($"/{assemblyName};component/assets/Localization/Language.xaml",
            CultureInfo.GetCultureInfo("ru-RU"));
    }

    // Регистрирует единый контур окна и API-очереди для неизменяемой конфигурации запуска.
    internal static void ConfigureSessionDependencies(IKernel kernel, ManagerSessionState state) {
        kernel.Bind<ManagerSessionState>().ToConstant(state);
        kernel.Bind<WindowPlatformEvents>().ToSelf().InSingletonScope();
        kernel.Bind<Dispatcher>().ToConstant(Dispatcher.CurrentDispatcher);
        kernel.Bind<IManagerRequestDispatcher>().To<ManagerExternalEventHandler>().InSingletonScope();
        kernel.Bind<ManagerDetailsPopover>().ToSelf();
        kernel.Bind<Func<ManagerDetailsPopover>>().ToMethod(context => {
            var owner = context.Kernel;
            return () => owner.Get<ManagerDetailsPopover>();
        });
        kernel.BindMainWindow<ManagerViewModel, ManagerWindow>();
        kernel.Bind<IManagerSession>().To<ManagerSession>().InSingletonScope();
    }

    // В отдельном процессе нужен только диалог прогресса в теме исходного окна.
    internal static void ConfigureBatchWindowDependencies(IKernel kernel, IUIThemeService theme) {
        kernel.Bind<IProgressDialogService>().To(Type.GetType(SystemPluginConfig.BatchProgressProvider, true))
            .WithPropertyValue(SystemPluginConfig.BatchProgressThemeProperty, theme);
    }

    // Регистрирует модальные настройки с единственной загрузкой исходных данных.
    internal static void ConfigureSettingsDependencies(IKernel kernel) {
        kernel.Bind<INavigationViewPageProvider>().To<NavigationViewPageProvider>().InSingletonScope();
        kernel.Bind<ISettingsDialogService>().To<SettingsDialogService>().InSingletonScope();
        kernel.Bind<SettingsLaunchContext>().ToMethod(context => {
            var repository = context.Kernel.Get<IPluginConfigRepository>();
            var saved = repository.LoadSettings();
            return new SettingsLaunchContext(saved ?? repository.GetDefaultLintelManagerSettings(), saved is not null);
        }).InSingletonScope();
        kernel.Bind<LintelManagerSettings>().ToMethod(context => context.Kernel.Get<SettingsLaunchContext>().Settings);
        kernel.Bind<FamilySettingsViewModel>().ToSelf().InSingletonScope()
            .WithConstructorArgument("hasSavedSettings",
                context => context.Kernel.Get<SettingsLaunchContext>().HasSavedSettings);
        kernel.Bind<GeneralSettingsViewModel>().ToSelf().InSingletonScope();
        kernel.Bind<PlacementSettingsViewModel>().ToSelf().InSingletonScope();
        kernel.BindOtherWindow<NameInputViewModel, NameInputWindow>();
        kernel.BindMainWindow<SettingsViewModel, SettingsWindow>();
    }

    // Показывает локализованные причины отказа и предлагает отдельную команду настроек.
    private static void ShowSettingsWarning(IMessageBoxService messages, ILocalizationService localization,
        System.Collections.Generic.IEnumerable<string> errors) {
        string reasons = string.Join(Environment.NewLine, errors.Select(localization.GetLocalizedString));
        messages.Show(reasons + Environment.NewLine + Environment.NewLine
            + localization.GetLocalizedString("Manager.SettingsCommandHint"),
            localization.GetLocalizedString("RevitLintelsManagerCommand.SettingsCheckNecessaryMessageTitle"),
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}

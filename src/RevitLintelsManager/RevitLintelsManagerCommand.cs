using System;
using System.Collections.Generic;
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
using RevitLintelsManager.Models.Settings;
using RevitLintelsManager.Services;
using RevitLintelsManager.Services.Configuration;
using RevitLintelsManager.Services.Geometry;
using RevitLintelsManager.Services.Navigation;
using RevitLintelsManager.Services.Processing;
using RevitLintelsManager.Services.Project;
using RevitLintelsManager.Services.Revit;
using RevitLintelsManager.Services.Rules;
using RevitLintelsManager.Services.Session;
using RevitLintelsManager.Services.Settings;
using RevitLintelsManager.ViewModels;
using RevitLintelsManager.Views;

using Wpf.Ui;
using Wpf.Ui.Abstractions;

namespace RevitLintelsManager;

[Transaction(TransactionMode.Manual)]
internal class RevitLintelsManagerCommand : BasePluginCommand {
    /// <summary>Создаёт основную команду менеджера.</summary>
    public RevitLintelsManagerCommand() {
        PluginName = nameof(RevitLintelsManager);
    }

    /// <summary>Проверяет настройки и передаёт владение контейнером немодальной сессии.</summary>
    protected override void Execute(UIApplication uiApplication) {
        var registration = ManagerSessionRegistration.RegisterOrActivate();
        if(registration is null) {
            return;
        }

        IKernel kernel = null;
        try {
            kernel = uiApplication.CreatePlatformServices();
            ConfigureDependencies(kernel);
            registration.KeepWindowResources(key => kernel.Get<ILocalizationService>().GetLocalizedString(key));
            var messages = kernel.Get<WpfUIMessageBoxService>();
            var localization = kernel.Get<ILocalizationService>();
            PluginName = localization.GetLocalizedString("Manager.Title");
            if(uiApplication.ActiveUIDocument is null
               || uiApplication.ActiveUIDocument.Document.IsFamilyDocument) {
                ShowSettingsWarning(messages, localization, ["Manager.Validation.ProjectRequired"]);
                return;
            }

            // Проверяет корпоративный шаблон и при первом запуске, до настройки проекта.
            _ = kernel.Get<ILintelConfigRuleResolver>().LintelConfigRules;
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

            ReportStartupFailure(
                kernel.Get<ILoggerService>(),
                kernel.Get<WpfUIMessageBoxService>(),
                kernel.Get<ILocalizationService>(),
                exception);
        } finally {
            try {
                kernel?.Dispose();
            } finally {
                registration?.Dispose();
            }
        }
    }

    // Сохраняет штатное сообщение команды и для отложенного открытия окна.
    private static void ReportStartupFailure(
        ILoggerService logger,
        IMessageBoxService messages,
        ILocalizationService localization,
        Exception exception) {
        logger.Warning(exception, localization.GetLocalizedString("Manager.StartFailed"));
        string message = IsInvalidSettingsJson(exception)
            ? "Manager.Validation.InvalidSettingsJson"
            : "Manager.StartFailed";
        ShowSettingsWarning(messages, localization, [message]);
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
        kernel.Bind<Func<Document, IGeometryReadContext>>()
            .ToMethod(context => {
                var localization = context.Kernel.Get<ILocalizationService>();
                return document => new GeometryReadContext(document, localization);
            });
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
        var hostLanguage = kernel.Get<ILanguageService>().HostLanguage;
        var defaultCulture = CultureInfo.GetCultureInfo(
            hostLanguage?.TwoLetterISOLanguageName == "en"
                ? "en-US"
                : "ru-RU");
        kernel.UseWpfLocalization(
            $"/{assemblyName};component/assets/Localization/Language.xaml",
            defaultCulture);
    }

    // Регистрирует единый контур окна и API-очереди для неизменяемой конфигурации запуска.
    private static void ConfigureSessionDependencies(IKernel kernel, ManagerSessionState state) {
        kernel.Bind<ManagerSessionState>().ToConstant(state);
        kernel.Bind<WindowPlatformEvents>().ToSelf().InSingletonScope();
        kernel.Bind<Dispatcher>().ToConstant(Dispatcher.CurrentDispatcher);
        kernel.Bind<IManagerRequestDispatcher>().To<ManagerExternalEventHandler>().InSingletonScope();
        kernel.Bind<ManagerDetailsPopover>().ToSelf();
        kernel.Bind<Func<ManagerDetailsPopover>>()
            .ToMethod(context => {
                var owner = context.Kernel;
                return () => owner.Get<ManagerDetailsPopover>();
            });
        kernel.BindMainWindow<ManagerViewModel, ManagerWindow>();
        kernel.UseWpfUIProgressDialog<ManagerSession>(1);
        kernel.Bind<IManagerSession>().To<ManagerSession>().InSingletonScope();
    }

    // Регистрирует модальные настройки с единственной загрузкой исходных данных.
    internal static void ConfigureSettingsDependencies(IKernel kernel) {
        kernel.Bind<INavigationViewPageProvider>().To<NavigationViewPageProvider>().InSingletonScope();
        kernel.Bind<IContentDialogService>().To<ContentDialogService>().InSingletonScope();
        kernel.Bind<ISettingsDialogService>().To<SettingsDialogService>().InSingletonScope();
        kernel.Bind<LintelManagerSettings>()
            .ToMethod(context => {
                var repository = context.Kernel.Get<IPluginConfigRepository>();
                return repository.LoadSettings() ?? repository.GetDefaultLintelManagerSettings();
            })
            .InSingletonScope();
        kernel.Bind<FamilySettingsViewModel>().ToSelf().InSingletonScope();
        kernel.Bind<GeneralSettingsViewModel>().ToSelf().InSingletonScope();
        kernel.Bind<PlacementSettingsViewModel>().ToSelf().InSingletonScope();
        kernel.BindMainWindow<SettingsViewModel, SettingsWindow>();
    }

    // Показывает локализованные причины отказа и предлагает отдельную команду настроек.
    private static void ShowSettingsWarning(
        IMessageBoxService messages,
        ILocalizationService localization,
        IEnumerable<string> errors) {
        string reasons = string.Join(
            Environment.NewLine,
            errors
                .Select(localization.GetLocalizedString));
        messages.Show(
            reasons
            + Environment.NewLine
            + Environment.NewLine
            + localization.GetLocalizedString("Manager.SettingsCommandHint"),
            localization.GetLocalizedString("RevitLintelsManagerCommand.SettingsCheckNecessaryMessageTitle"),
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }
}

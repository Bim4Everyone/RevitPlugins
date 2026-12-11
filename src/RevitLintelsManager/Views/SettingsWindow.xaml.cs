using System.Windows;
using System.Windows.Threading;

using dosymep.SimpleServices;

using RevitLintelsManager.ViewModels;
using RevitLintelsManager.Views.Pages;

using Wpf.Ui;
using Wpf.Ui.Abstractions;

namespace RevitLintelsManager.Views;

/// <summary>
///     Класс главного окна плагина.
/// </summary>
internal partial class SettingsWindow {
    /// <summary>
    ///     Иницализирует главное окно плагина.
    /// </summary>
    public SettingsWindow(
        INavigationViewPageProvider navigationViewPageProvider,
        IContentDialogService contentDialogService,
        ILoggerService loggerService,
        ISerializationService serializationService,
        ILanguageService languageService,
        ILocalizationService localizationService,
        IUIThemeService uiThemeService,
        IUIThemeUpdaterService themeUpdaterService)
        : base(
            loggerService,
            serializationService,
            languageService,
            localizationService,
            uiThemeService,
            themeUpdaterService) {
        InitializeComponent();
        contentDialogService.SetDialogHost(_dialogHost);

        DataContextChanged += OnDataContextChanged;

        // Берёт типы страниц из сборки открытого окна при нескольких загрузках DLL.
        _familySettingsItem.TargetPageType = typeof(FamilySettingsPage);
        _placementSettingsItem.TargetPageType = typeof(PlacementSettingsPage);
        _generalSettingsItem.TargetPageType = typeof(GeneralSettingsPage);
        _rootNavigationView.SetPageProviderService(navigationViewPageProvider);

        Dispatcher.BeginInvoke(
            DispatcherPriority.Loaded,
            () => { _rootNavigationView.Navigate(typeof(FamilySettingsPage)); });
    }

    public override string PluginName => nameof(RevitLintelsManager);
    public override string ProjectConfigName => nameof(SettingsWindow);

    // Завершает модальные настройки после успешного сохранения.
    private void CloseAcceptedView() {
        DialogResult = true;
    }

    // Переносит подписку на завершение диалога при замене модели представления.
    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e) {
        if(e.OldValue is SettingsViewModel oldViewModel) {
            oldViewModel.CloseRequested -= CloseAcceptedView;
        }

        if(e.NewValue is SettingsViewModel viewModel) {
            viewModel.CloseRequested += CloseAcceptedView;
        }
    }

    // Закрывает окно с результатом отмены.
    private void ButtonCancel_Click(object sender, RoutedEventArgs e) {
        DialogResult = false;
    }
}

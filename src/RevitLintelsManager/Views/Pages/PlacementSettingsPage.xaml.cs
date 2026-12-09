using System.Windows.Controls;
using System.Windows.Data;

using dosymep.SimpleServices;

using RevitLintelsManager.ViewModels;

namespace RevitLintelsManager.Views.Pages;

internal partial class PlacementSettingsPage {
    /// <summary>Привязывает страницу к редактору правил расстановки.</summary>
    public PlacementSettingsPage(
        SettingsViewModel viewModel,
        ILoggerService loggerService,
        ILanguageService languageService,
        ILocalizationService localizationService,
        IUIThemeService uiThemeService,
        IUIThemeUpdaterService themeUpdaterService)
        : base(loggerService, languageService, localizationService, uiThemeService, themeUpdaterService) {
        InitializeComponent();
        DataContext = viewModel.PlacementSettingsViewModel;
    }

    // Повторно применяет назначение типоразмера после смены списка типов семейства.
    private void OnLintelTypesUpdated(object sender, DataTransferEventArgs e) {
        if(sender is ComboBox comboBox
           && e.Property == ItemsControl.ItemsSourceProperty) {
            comboBox.GetBindingExpression(ComboBox.SelectedValueProperty)?.UpdateTarget();
        }
    }
}

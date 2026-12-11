using System;
using System.Threading.Tasks;
using System.Windows;

using dosymep.SimpleServices;

using RevitLintelsManager.ViewModels;
using RevitLintelsManager.Views;

using Wpf.Ui;
using Wpf.Ui.Controls;

namespace RevitLintelsManager.Services.Settings;

internal class SettingsDialogService(
    IContentDialogService contentDialogService,
    ILocalizationService localization) : ISettingsDialogService {
    /// <inheritdoc />
    public async Task<string> RequestNameAsync(string title, string initialName, Func<string, bool> validate) {
        var host = contentDialogService.GetDialogHost();
        var viewModel = new NameInputViewModel(localization, title, initialName, validate);
        var dialog = new NameInputDialog(host, viewModel);
        host.Unloaded += CloseDialog;
        try {
            return await dialog.ShowAsync() == ContentDialogResult.Primary
                ? viewModel.Name.Trim()
                : null;
        } finally {
            host.Unloaded -= CloseDialog;
        }

        void CloseDialog(object sender, RoutedEventArgs args) {
            dialog.Hide(ContentDialogResult.None);
        }
    }
}

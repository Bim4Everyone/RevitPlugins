using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using RevitLintelsManager.ViewModels;

using Wpf.Ui.Controls;

namespace RevitLintelsManager.Views;

internal partial class NameInputDialog {
    public NameInputDialog(ContentPresenter host, NameInputViewModel viewModel)
        : base(host) {
        InitializeComponent();
        DataContext = viewModel;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e) {
        if(e.Key == Key.Escape) {
            e.Handled = true;
            Hide(ContentDialogResult.None);
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e) {
        _nameTextBox.Focus();
        _nameTextBox.SelectAll();
    }
}

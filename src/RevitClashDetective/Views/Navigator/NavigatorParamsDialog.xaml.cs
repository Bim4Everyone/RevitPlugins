using RevitClashDetective.ViewModels.Settings;

using Wpf.Ui;

namespace RevitClashDetective.Views.Navigator;

internal partial class NavigatorParamsDialog {
    public NavigatorParamsDialog(SettingsViewModel vm, IContentDialogService dialogService)
        : base(dialogService.GetDialogHost()) {
        InitializeComponent();
        DataContext = vm;
    }
}

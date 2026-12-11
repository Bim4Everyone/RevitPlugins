using RevitClashDetective.ViewModels.Navigator;

using Wpf.Ui;

namespace RevitClashDetective.Views.Navigator;

internal partial class LoadModeDialog {
    public LoadModeDialog(LoadModeViewModel vm, IContentDialogService dialogService)
        : base(dialogService.GetDialogHost()) {
        InitializeComponent();
        DataContext = vm;
    }
}

using RevitClashDetective.ViewModels.Common;

using Wpf.Ui;

namespace RevitClashDetective.Views.Navigator;

internal partial class ClashRenameDialog {
    public ClashRenameDialog(EntityNameViewModel vm, IContentDialogService dialogService)
        : base(dialogService.GetDialogHost()) {
        InitializeComponent();
        DataContext = vm;
    }
}

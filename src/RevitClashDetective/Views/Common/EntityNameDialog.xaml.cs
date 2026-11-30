using RevitClashDetective.ViewModels.Common;

using Wpf.Ui;

namespace RevitClashDetective.Views.Common;

internal partial class EntityNameDialog {
    public EntityNameDialog(EntityNameViewModel vm, IContentDialogService dialogService)
        : base(dialogService.GetDialogHost()) {
        InitializeComponent();
        DataContext = vm;
    }
}

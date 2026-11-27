using RevitClashDetective.ViewModels.Navigator.ClashList;

using Wpf.Ui;

namespace RevitClashDetective.Views.Navigator;

internal partial class ColumnsDialog {
    public ColumnsDialog(ColumnsSelectionViewModel vm, IContentDialogService dialogService)
        : base(dialogService.GetDialogHost()) {
        InitializeComponent();
        DataContext = vm;
    }
}

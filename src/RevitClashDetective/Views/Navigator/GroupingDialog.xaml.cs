using RevitClashDetective.ViewModels.Navigator.ClashList;

using Wpf.Ui;

namespace RevitClashDetective.Views.Navigator;

internal partial class GroupingDialog {
    public GroupingDialog(ClashGroupingViewModel vm, IContentDialogService dialogService)
        : base(dialogService.GetDialogHost()) {
        InitializeComponent();
        DataContext = vm;
    }
}

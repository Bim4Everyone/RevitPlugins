using RevitClashDetective.ViewModels.Navigator.ClashList;

using Wpf.Ui;

namespace RevitClashDetective.Views.Navigator;

internal partial class FilterDialog {
    public FilterDialog(ClashFilterViewModel vm, IContentDialogService dialogService)
        : base(dialogService.GetDialogHost()) {
        InitializeComponent();
        DataContext = vm;
    }
}

using RevitClashDetective.ViewModels.Navigator;

using Wpf.Ui;

namespace RevitClashDetective.Views.Navigator;

internal partial class ReportsMergeDialog {
    public ReportsMergeDialog(ReportsMergeViewModel vm, IContentDialogService dialogService)
        : base(dialogService.GetDialogHost()) {
        InitializeComponent();
        DataContext = vm;
    }
}

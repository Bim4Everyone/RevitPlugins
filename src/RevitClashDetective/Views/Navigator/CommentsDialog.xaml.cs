using RevitClashDetective.ViewModels.Navigator;

using Wpf.Ui;

namespace RevitClashDetective.Views.Navigator;

internal partial class CommentsDialog {
    public CommentsDialog(ICommentable vm, IContentDialogService dialogService)
        : base(dialogService.GetDialogHost()) {
        InitializeComponent();
        DataContext = vm;
    }
}

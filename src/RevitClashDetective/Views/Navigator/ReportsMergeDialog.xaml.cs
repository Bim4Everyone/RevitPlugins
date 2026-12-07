using System.Windows;
using System.Windows.Controls;

using RevitClashDetective.ViewModels.Navigator;

using Wpf.Ui;

namespace RevitClashDetective.Views.Navigator;

internal partial class ReportsMergeDialog {
    public ReportsMergeDialog(ReportsMergeViewModel vm, IContentDialogService dialogService)
        : base(dialogService.GetDialogHost()) {
        InitializeComponent();
        DataContext = vm;
    }

    private void OnConflictTreeLoaded(object sender, RoutedEventArgs e) {
        if(_tree.SelectedItem is not null
           || _tree.ItemContainerGenerator.ContainerFromIndex(0) is not TreeViewItem report) {
            return;
        }

        report.IsExpanded = true;
        report.UpdateLayout();
        if(report.ItemContainerGenerator.ContainerFromIndex(0) is not TreeViewItem group) {
            return;
        }

        group.IsExpanded = true;
        group.UpdateLayout();
        if(group.ItemContainerGenerator.ContainerFromIndex(0) is TreeViewItem conflict) {
            conflict.IsSelected = true;
            conflict.BringIntoView();
        }
    }

    private void OnConflictTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e) {
        if(DataContext is ReportsMergeViewModel vm && e.NewValue is ClashMergePairViewModel pair) {
            vm.SelectedClashMergePairItem = pair;
        }
    }
}

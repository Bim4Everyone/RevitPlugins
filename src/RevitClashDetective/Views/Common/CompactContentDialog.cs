using System.Windows;
using System.Windows.Controls;

using Wpf.Ui.Controls;

namespace RevitClashDetective.Views.Common;

internal class CompactContentDialog : ContentDialog {
    public CompactContentDialog() { }

    protected CompactContentDialog(ContentPresenter dialogHost) : base(dialogHost) { }

    public override void OnApplyTemplate() {
        base.OnApplyTemplate();
        if(GetTemplateChild("PART_ContentScroll") is FrameworkElement scroll) {
            scroll.Margin = new Thickness(scroll.Margin.Left, 12, scroll.Margin.Right, 8);
        }
    }
}

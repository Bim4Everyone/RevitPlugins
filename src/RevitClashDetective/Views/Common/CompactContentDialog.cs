using System.Windows;
using System.Windows.Controls;

using Wpf.Ui.Controls;

namespace RevitClashDetective.Views.Common;

internal class CompactContentDialog : ContentDialog {
    public CompactContentDialog() { }

    public CompactContentDialog(ContentPresenter dialogHost) : base(dialogHost) { }
}

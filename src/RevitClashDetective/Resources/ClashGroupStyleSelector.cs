using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

using RevitClashDetective.ViewModels.Navigator.ClashList;

namespace RevitClashDetective.Resources;

internal class ClashGroupStyleSelector : StyleSelector {
    public Style CardStyle { get; set; }
    public Style PlainStyle { get; set; }

    public override Style SelectStyle(object item, DependencyObject container) {
        return item is CollectionViewGroup { Name: ClashChunk { IsWhole: true } } ? PlainStyle : CardStyle;
    }
}

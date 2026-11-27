using System.Windows;
using System.Windows.Controls;

namespace RevitClashDetective.Resources;

/// <summary>
/// Ключ столбца списка коллизий. Совпадает с названием свойства коллизии, которое показывает столбец.
/// </summary>
internal static class ClashColumn {
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key",
        typeof(string),
        typeof(ClashColumn),
        new PropertyMetadata(null));

    public static string GetKey(DataGridColumn column) {
        return (string) column.GetValue(KeyProperty);
    }

    public static void SetKey(DataGridColumn column, string value) {
        column.SetValue(KeyProperty, value);
    }
}

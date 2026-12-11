using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using Microsoft.Xaml.Behaviors;

using RevitClashDetective.ViewModels.Navigator;

namespace RevitClashDetective.Resources;

/// <summary>
/// Переводит ячейку заданного столбца в режим редактирования одним щелчком
/// и не сбрасывает множественное выделение строк, чтобы новое значение применилось ко всем выделенным строкам.
/// </summary>
internal class EditCellOnClickBehavior : Behavior<DataGrid> {
    public static readonly DependencyProperty EditableColumnKeyProperty = DependencyProperty.Register(
        nameof(EditableColumnKey),
        typeof(string),
        typeof(EditCellOnClickBehavior),
        new PropertyMetadata(null));

    public string EditableColumnKey {
        get => (string) GetValue(EditableColumnKeyProperty);
        set => SetValue(EditableColumnKeyProperty, value);
    }

    protected override void OnAttached() {
        AssociatedObject.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
    }

    protected override void OnDetaching() {
        AssociatedObject.PreviewMouseLeftButtonDown -= OnPreviewMouseLeftButtonDown;
    }

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) {
        if(Keyboard.Modifiers != ModifierKeys.None
            || e.OriginalSource is not DependencyObject source) {
            return;
        }

        var cell = FindAncestor<DataGridCell>(source);
        if(cell is null
            || cell.DataContext is not ClashViewModel item
            || cell.IsEditing
            || cell.IsReadOnly
            || ClashColumn.GetKey(cell.Column) != EditableColumnKey) {
            return;
        }

        var grid = AssociatedObject;
        if(!grid.SelectedItems.Contains(item)) {
            grid.SelectedItem = item;
        }
        grid.CurrentCell = new DataGridCellInfo(cell);
        if(grid.BeginEdit()) {
            e.Handled = true;
            grid.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => {
                if(cell.IsEditing && ReferenceEquals(cell.DataContext, item)) {
                    OpenComboBox(cell);
                }
            });
        }
    }

    private void OpenComboBox(DependencyObject root) {
        var comboBox = FindDescendants<ComboBox>(root).FirstOrDefault();
        if(comboBox is not null && comboBox.IsEnabled) {
            comboBox.Focus();
            comboBox.IsDropDownOpen = true;
        }
    }

    private T FindAncestor<T>(DependencyObject element) where T : DependencyObject {
        while(element is not null and not T) {
            element = element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }

        return element as T;
    }

    private IEnumerable<T> FindDescendants<T>(DependencyObject root)
        where T : DependencyObject {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for(int i = 0; i < count; i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            if(child is T match) {
                yield return match;
            }
            foreach(var descendant in FindDescendants<T>(child)) {
                yield return descendant;
            }
        }
    }
}

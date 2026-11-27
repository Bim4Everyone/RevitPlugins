using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

using Microsoft.Xaml.Behaviors;

using RevitClashDetective.ViewModels.Navigator.ClashList;

namespace RevitClashDetective.Resources;

/// <summary>
/// Показывает столбцы списка коллизий по ключам и создает столбцы дополнительных параметров элементов
/// </summary>
internal class ClashColumnsBehavior : Behavior<DataGrid> {
    public static readonly DependencyProperty VisibleColumnKeysProperty = DependencyProperty.Register(
        nameof(VisibleColumnKeys),
        typeof(IEnumerable<string>),
        typeof(ClashColumnsBehavior),
        new PropertyMetadata(null, OnVisibleColumnKeysChanged));

    public static readonly DependencyProperty ElementParamPropertiesProperty = DependencyProperty.Register(
        nameof(ElementParamProperties),
        typeof(IEnumerable<ClashPropertyViewModel>),
        typeof(ClashColumnsBehavior),
        new PropertyMetadata(null, OnElementParamPropertiesChanged));

    private readonly List<DataGridColumn> _generatedColumns = [];

    public IEnumerable<string> VisibleColumnKeys {
        get => (IEnumerable<string>) GetValue(VisibleColumnKeysProperty);
        set => SetValue(VisibleColumnKeysProperty, value);
    }

    public IEnumerable<ClashPropertyViewModel> ElementParamProperties {
        get => (IEnumerable<ClashPropertyViewModel>) GetValue(ElementParamPropertiesProperty);
        set => SetValue(ElementParamPropertiesProperty, value);
    }

    protected override void OnAttached() {
        RebuildParamColumns();
        UpdateVisibility();
    }

    private static void OnVisibleColumnKeysChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
        var behavior = (ClashColumnsBehavior) d;
        if(e.OldValue is INotifyCollectionChanged oldKeys) {
            oldKeys.CollectionChanged -= behavior.OnKeysCollectionChanged;
        }
        if(e.NewValue is INotifyCollectionChanged newKeys) {
            newKeys.CollectionChanged += behavior.OnKeysCollectionChanged;
        }
        behavior.UpdateVisibility();
    }

    private static void OnElementParamPropertiesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
        var behavior = (ClashColumnsBehavior) d;
        behavior.RebuildParamColumns();
        behavior.UpdateVisibility();
    }

    private void OnKeysCollectionChanged(object sender, NotifyCollectionChangedEventArgs e) {
        UpdateVisibility();
    }

    private void RebuildParamColumns() {
        if(AssociatedObject is null) {
            return;
        }

        foreach(var column in _generatedColumns) {
            AssociatedObject.Columns.Remove(column);
        }
        _generatedColumns.Clear();
        foreach(var property in ElementParamProperties ?? []) {
            var column = new DataGridTextColumn() {
                Header = property.DisplayName,
                Width = 110,
                Binding = new Binding(property.PropertyPath) { Mode = BindingMode.OneWay },
                SortMemberPath = property.PropertyPath,
                IsReadOnly = true,
                ElementStyle = AssociatedObject.TryFindResource("ReadOnlyTextColumnElement") as Style
            };
            ClashColumn.SetKey(column, property.Key);
            _generatedColumns.Add(column);
            AssociatedObject.Columns.Add(column);
        }
    }

    private void UpdateVisibility() {
        if(AssociatedObject is null) {
            return;
        }

        var keys = (VisibleColumnKeys ?? []).ToHashSet();
        foreach(var column in AssociatedObject.Columns) {
            string key = ClashColumn.GetKey(column);
            if(key is not null) {
                column.Visibility = keys.Contains(key) ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }
}

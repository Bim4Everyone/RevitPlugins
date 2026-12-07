using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

using Microsoft.Xaml.Behaviors;

using RevitClashDetective.ViewModels.Navigator;
using RevitClashDetective.ViewModels.Navigator.ClashList;

namespace RevitClashDetective.Resources;

/// <summary>
/// Создает текстовые столбцы каталога и применяет список видимых столбцов
/// </summary>
internal class ClashColumnsBehavior : Behavior<DataGrid> {
    public static readonly DependencyProperty VisibleColumnKeysProperty = DependencyProperty.Register(
        nameof(VisibleColumnKeys),
        typeof(IEnumerable<string>),
        typeof(ClashColumnsBehavior),
        new PropertyMetadata(null, OnVisibleColumnKeysChanged));

    public static readonly DependencyProperty PropertiesProperty = DependencyProperty.Register(
        nameof(Properties),
        typeof(IEnumerable<ClashPropertyViewModel>),
        typeof(ClashColumnsBehavior),
        new PropertyMetadata(null, OnPropertiesChanged));

    private readonly Dictionary<string, DataGridTextColumn> _generatedColumns = [];

    public IEnumerable<string> VisibleColumnKeys {
        get => (IEnumerable<string>) GetValue(VisibleColumnKeysProperty);
        set => SetValue(VisibleColumnKeysProperty, value);
    }

    public IEnumerable<ClashPropertyViewModel> Properties {
        get => (IEnumerable<ClashPropertyViewModel>) GetValue(PropertiesProperty);
        set => SetValue(PropertiesProperty, value);
    }

    protected override void OnAttached() {
        UpdateTextColumns();
        UpdateVisibility();
    }

    protected override void OnDetaching() {
        foreach(var column in _generatedColumns.Values) {
            AssociatedObject.Columns.Remove(column);
        }
        _generatedColumns.Clear();
    }

    private static void OnVisibleColumnKeysChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
        var behavior = (ClashColumnsBehavior) d;
        behavior.UpdateVisibility();
    }

    private static void OnPropertiesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
        var behavior = (ClashColumnsBehavior) d;
        behavior.UpdateTextColumns();
        behavior.UpdateVisibility();
    }

    private void UpdateTextColumns() {
        if(AssociatedObject is null) {
            return;
        }

        var templateKeys = AssociatedObject.Columns.OfType<DataGridTemplateColumn>().Select(ClashColumn.GetKey)
            .ToHashSet();
        var properties = (Properties ?? []).Where(property => !templateKeys.Contains(property.Key))
            .ToArray();
        var keys = properties.Select(property => property.Key).ToHashSet();
        foreach(string key in _generatedColumns.Keys.Where(key => !keys.Contains(key)).ToArray()) {
            AssociatedObject.Columns.Remove(_generatedColumns[key]);
            _generatedColumns.Remove(key);
        }
        foreach(var property in properties) {
            if(!_generatedColumns.TryGetValue(property.Key, out var column)) {
                column = new DataGridTextColumn {
                    Header = property.IsElementParam
                        ? property.DisplayName
                        : new Wpf.Ui.Controls.TextBlock { Text = property.ColumnHeader },
                    Width = GetColumnWidth(property.Key),
                    IsReadOnly = true,
                    ElementStyle = AssociatedObject.TryFindResource("ReadOnlyTextColumnElement") as Style
                };
                ClashColumn.SetKey(column, property.Key);
                _generatedColumns.Add(property.Key, column);
                SetColumnBinding(column, property);
                AssociatedObject.Columns.Add(column);
            } else if(column.SortMemberPath != property.PropertyPath) {
                SetColumnBinding(column, property);
            }
        }
    }

    private void SetColumnBinding(DataGridTextColumn column, ClashPropertyViewModel property) {
        column.Binding = new Binding(property.ColumnBindingPath) { Mode = BindingMode.OneWay };
        column.SortMemberPath = property.PropertyPath;
    }

    private int GetColumnWidth(string key) {
        return key switch {
            nameof(IClashViewModel.FirstElementIntersectionPercentage)
                or nameof(IClashViewModel.SecondElementIntersectionPercentage) => 70,
            nameof(IClashViewModel.FirstId) or nameof(IClashViewModel.SecondId) => 80,
            nameof(IClashViewModel.IntersectionVolume)
                or nameof(IClashViewModel.FirstLevel) or nameof(IClashViewModel.SecondLevel)
                or nameof(IClashViewModel.FirstElementVolume) or nameof(IClashViewModel.SecondElementVolume) => 90,
            nameof(IClashViewModel.FirstCategory) or nameof(IClashViewModel.SecondCategory) => 116,
            nameof(IClashViewModel.FirstDocumentName) or nameof(IClashViewModel.SecondDocumentName) => 150,
            nameof(IClashViewModel.FirstFamilyName) or nameof(IClashViewModel.SecondFamilyName)
                or nameof(IClashViewModel.FirstTypeName) or nameof(IClashViewModel.SecondTypeName) => 170,
            _ => 110
        };
    }

    private void UpdateVisibility() {
        if(AssociatedObject is null) {
            return;
        }

        var keys = (VisibleColumnKeys ?? []).ToArray();
        var keyedColumns = new Dictionary<string, DataGridColumn>();
        int unkeyedColumns = 0;
        foreach(var column in AssociatedObject.Columns) {
            string key = ClashColumn.GetKey(column);
            if(key is null) {
                unkeyedColumns++;
                continue;
            }
            keyedColumns.Add(key, column);
            column.Visibility = keys.Contains(key) ? Visibility.Visible : Visibility.Collapsed;
        }

        int position = unkeyedColumns;
        foreach(string key in keys) {
            if(keyedColumns.TryGetValue(key, out var column)) {
                column.DisplayIndex = position++;
            }
        }
    }
}

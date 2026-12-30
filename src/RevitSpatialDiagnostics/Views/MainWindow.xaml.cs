using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using dosymep.SimpleServices;

using RevitSpatialDiagnostics.ViewModels;

namespace RevitSpatialDiagnostics.Views;

/// <summary>Немодальное окно диагностики на платформе WPF UI.</summary>
internal partial class MainWindow {
    private readonly Dictionary<object, double> _scrollPositions = [];
    private PlanPickerWindow? _pickerWindow;

    /// <summary>Подключает службы базового окна и ограничивает исходный размер доступной областью.</summary>
    public MainWindow(
        ILoggerService loggerService,
        ISerializationService serializationService,
        ILanguageService languageService,
        ILocalizationService localizationService,
        IUIThemeService uiThemeService,
        IUIThemeUpdaterService themeUpdaterService)
        : base(
            loggerService,
            serializationService,
            languageService,
            localizationService,
            uiThemeService,
            themeUpdaterService) {
        InitializeComponent();
        FitToScreen();
    }

    /// <inheritdoc />
    public override string PluginName => nameof(RevitSpatialDiagnostics);

    /// <inheritdoc />
    public override string ProjectConfigName => nameof(MainWindow);

    /// <summary>Переиспользует окно выбора в пределах одного сеанса, не блокируя цикл Idling Revit.</summary>
    public void SetPicker(PlanPickerViewModel? picker) {
        if(picker == null || picker.IsCancelled) {
            _pickerWindow?.Dismiss();
            return;
        }

        _pickerWindow ??= new PlanPickerWindow(this) { Owner = this };
        if(_pickerWindow.DataContext == picker && _pickerWindow.IsVisible) {
            return;
        }

        _pickerWindow.DataContext = picker;
        _pickerWindow.Show();
        IsEnabled = false;
        _pickerWindow.Activate();
    }

    /// <inheritdoc />
    protected override void OnContentRendered(EventArgs e) {
        base.OnContentRendered(e);
        FocusSelectedObject(this);
    }

    // Переводит клавиатурный фокус на исходное выделение без изменения активного вида Revit.
    private static bool FocusSelectedObject(DependencyObject root) {
        if(root is DataGrid { Name: "Objects", SelectedItem: not null } grid) {
            grid.ScrollIntoView(grid.SelectedItem);
            grid.UpdateLayout();
            if(grid.ItemContainerGenerator.ContainerFromItem(grid.SelectedItem) is DataGridRow row) {
                return row.Focus();
            }
        }

        for(int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            if(FocusSelectedObject(child)) {
                return true;
            }
        }

        return false;
    }

    // Учитывает масштаб Windows при первом отображении.
    private void FitToScreen() {
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
    }

    // У каждой вкладки своя позиция прокрутки, даже когда WPF повторно использует шаблон.
    private void RestoreTabScroll(object sender, DependencyPropertyChangedEventArgs e) {
        var scroll = (ScrollViewer) sender;
        if(e.OldValue != null) {
            _scrollPositions[e.OldValue] = scroll.VerticalOffset;
        }

        if(e.NewValue != null && _scrollPositions.TryGetValue(e.NewValue, out double offset)) {
            scroll.ScrollToVerticalOffset(offset);
        } else {
            scroll.ScrollToTop();
        }
    }

    // После раскрытия нижней группы оставляет её заголовок и начало таблицы в поле зрения.
    private void ShowExpandedGroup(object sender, RoutedEventArgs e) {
        if(e.OriginalSource is not Expander { IsLoaded: true } group) {
            return;
        }

        var scroll = (ScrollViewer) sender;
        scroll.UpdateLayout();
        double top = group.TranslatePoint(new Point(), scroll).Y;
        scroll.ScrollToVerticalOffset(scroll.VerticalOffset + top - group.Margin.Top);
    }

    // Закрывает немодальное окно без обращения к DialogResult.
    private void CloseWindow(object sender, RoutedEventArgs e) {
        Close();
    }
}

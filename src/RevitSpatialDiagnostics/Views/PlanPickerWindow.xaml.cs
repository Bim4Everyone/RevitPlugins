using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using RevitSpatialDiagnostics.ViewModels;

namespace RevitSpatialDiagnostics.Views;

/// <summary>Дочернее окно выбора плана с темой и языком текущего сеанса диагностики.</summary>
internal partial class PlanPickerWindow {
    private readonly HashSet<DataGridRow> _realizedRows = [];
    private readonly DispatcherTimer _settle = new(DispatcherPriority.Background);
    private string[] _viewport = [];
    private string? _selectedId;
    private bool _readingViewport;

    /// <summary>Подключает те же службы платформы, что и у владельца.</summary>
    public PlanPickerWindow(MainWindow owner)
        : base(
            owner.LoggerService,
            owner.SerializationService,
            owner.LanguageService,
            owner.LocalizationService,
            owner.UIThemeService,
            owner.ThemeUpdaterService) {
        InitializeComponent();
        _settle.Interval = TimeSpan.FromMilliseconds(1000);
        _settle.Tick += PublishViewport;
        DataContextChanged += OnPickerChanged;
        StateChanged += ResetViewport;
        Plans.IsVisibleChanged += OnTableVisibilityChanged;
        Plans.PreviewMouseWheel += OnMouseWheel;
        Plans.AddHandler(ScrollBar.ScrollEvent, new ScrollEventHandler(OnScrollBar), true);
        Plans.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnPlansScrolled));
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
    }

    /// <inheritdoc />
    public override string PluginName => nameof(RevitSpatialDiagnostics);

    /// <inheritdoc />
    public override string ProjectConfigName => nameof(PlanPickerWindow);

    /// <summary>Возвращает управление диагностике и освобождает снимки выбранного помещения.</summary>
    public void Dismiss() {
        if(DataContext == null) {
            return;
        }

        if(Owner != null) {
            Owner.IsEnabled = true;
        }

        Hide();
        DataContext = null;
    }

    /// <inheritdoc />
    protected override void OnClosing(CancelEventArgs e) {
        base.OnClosing(e);
        if(DataContext is PlanPickerViewModel picker && Owner?.IsVisible == true) {
            e.Cancel = true;
            picker.Cancel();
            Dispatcher.InvokeAsync(DismissCancelled);
        }
    }

    /// <inheritdoc />
    protected override void OnPreviewKeyDown(KeyEventArgs e) {
        base.OnPreviewKeyDown(e);
        if(Plans.IsKeyboardFocusWithin && e.Key is Key.PageDown or Key.PageUp or Key.Home or Key.End) {
            BeginScroll();
        }

        if(e.Key == Key.Escape) {
            e.Handled = true;
            Close();
        } else if(e.Key == Key.Enter && Plans.IsKeyboardFocusWithin) {
            e.Handled = true;
            ConfirmSelection();
        }
    }

    // У переиспользуемого окна таймер и обработчики относятся только к текущей модели выбора.
    private void OnPickerChanged(object sender, DependencyPropertyChangedEventArgs e) {
        _selectedId = null;
        if(e.OldValue is PlanPickerViewModel previous) {
            previous.ViewportInvalidated -= ResetViewport;
            previous.SetViewport([]);
        }

        if(e.NewValue is PlanPickerViewModel picker) {
            picker.ViewportInvalidated += ResetViewport;
        }

        ResetViewport(sender, EventArgs.Empty);
    }

    // Скрытая таблица не оставляет в очереди ранее отображавшиеся строки.
    private void OnTableVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) {
        ResetViewport(sender, EventArgs.Empty);
    }

    // Колесо мыши может сместить изображение до очередного события раскладки.
    private void OnMouseWheel(object sender, MouseWheelEventArgs e) {
        BeginScroll();
    }

    // При перетаскивании ползунка не проверяем промежуточные страницы.
    private void OnScrollBar(object sender, ScrollEventArgs e) {
        BeginScroll();
    }

    // Действие пользователя снимает ручную остановку, но не включает полный обход.
    private void BeginScroll() {
        if(DataContext is PlanPickerViewModel picker) {
            picker.ScrollStarted();
        }

        ResetViewport(this, EventArgs.Empty);
    }

    // Отзывает прежнюю страницу сразу, новую измеряет только после раскладки WPF.
    private void ResetViewport(object? sender, EventArgs e) {
        _settle.Stop();
        _viewport = [];
        if(DataContext is PlanPickerViewModel picker) {
            picker.SetViewport([]);
            ScheduleViewportRead();
        }
    }

    // Использует тот же сценарий отмены для кнопки, Escape и системного крестика.
    private void CancelSelection(object sender, RoutedEventArgs e) {
        Close();
    }

    // Hide недоступен во время Closing. За время ожидания владелец мог открыть другое помещение.
    private void DismissCancelled() {
        if(IsVisible && DataContext is PlanPickerViewModel { IsCancelled: true }) {
            Dismiss();
        }
    }

    // Щелчок по автоматически выделенной строке не меняет SelectedItem, но ускоряет проверку этого плана.
    private void PreferCurrentRow(object sender, MouseButtonEventArgs e) {
        if(DataContext is not PlanPickerViewModel picker || e.OriginalSource is not DependencyObject source) {
            return;
        }

        if(ItemsControl.ContainerFromElement(Plans, source) is DataGridRow { Item: PlanRowViewModel row }
           && row == Plans.SelectedItem && row.Plan.IsLoading) {
            picker.PreferSelection();
        }
    }

    // Собирает только созданные виртуализированной таблицей контейнеры.
    private void TrackPlanRow(object sender, DataGridRowEventArgs e) {
        _realizedRows.Add(e.Row);
        ScheduleViewportRead();
    }

    // Не удерживает выгруженные строки при замене списка и повторном использовании окна.
    private void ForgetPlanRow(object sender, DataGridRowEventArgs e) {
        _realizedRows.Remove(e.Row);
        ScheduleViewportRead();
    }

    // При прокрутке WPF может переиспользовать все контейнеры без пересоздания.
    private void OnPlansScrolled(object sender, ScrollChangedEventArgs e) {
        if(e.VerticalChange != 0 || e.ViewportHeightChange != 0) {
            ResetViewport(sender, e);
        } else {
            ScheduleViewportRead();
        }
    }

    // Объединяет все изменения одной порции и ждёт завершения раскладки.
    private void ScheduleViewportRead() {
        if(!_readingViewport) {
            _readingViewport = true;
            Dispatcher.InvokeAsync(ReadViewport, DispatcherPriority.Loaded);
        }
    }

    // Изменение текста статуса в тех же строках не должно откладывать проверку соседей.
    private void ReadViewport() {
        _readingViewport = false;
        if(DataContext is not PlanPickerViewModel picker) {
            return;
        }

        var ids = GetVisibleIds();
        if(_viewport.SequenceEqual(ids)) {
            return;
        }

        _settle.Stop();
        _viewport = ids;
        picker.SetViewport([]);
        if(ids.Length > 0) {
            _settle.Start();
        }
    }

    // Повторно сверяет страницу в момент срабатывания таймера, включая поиск и сворачивание окна.
    private void PublishViewport(object? sender, EventArgs e) {
        _settle.Stop();
        if(DataContext is not PlanPickerViewModel picker || picker.IsCancelled) {
            return;
        }

        if(_viewport.SequenceEqual(GetVisibleIds())) {
            picker.SetViewport(_viewport);
        } else {
            ReadViewport();
        }
    }

    // Учитывает только реально видимые части строк, включая нижнюю неполную строку.
    private string[] GetVisibleIds() {
        if(!Plans.IsVisible || WindowState == WindowState.Minimized) {
            return [];
        }

        return _realizedRows
            .Where(IsInViewport)
            .OrderBy(row => row.GetIndex())
            .Select(row => row.Item)
            .OfType<PlanRowViewModel>()
            .Select(row => row.Plan.UniqueId)
            .ToArray();
    }

    // Соседние строки WPF оставляет в памяти за пределами области прокрутки.
    private bool IsInViewport(DataGridRow row) {
        if(!row.IsVisible || row.ActualHeight <= 0 || !Plans.IsAncestorOf(row)) {
            return false;
        }

        DependencyObject? parent = VisualTreeHelper.GetParent(row);
        while(parent != null && parent is not ScrollContentPresenter && parent != Plans) {
            parent = VisualTreeHelper.GetParent(parent);
        }

        var viewport = parent as FrameworkElement ?? Plans;
        double top = row.TranslatePoint(new Point(), viewport).Y;
        return top < viewport.ActualHeight && top + row.ActualHeight > 0;
    }

    // При двойном щелчке над заголовками, полосами прокрутки и пустой областью перехода нет.
    private void OpenPlan(object sender, MouseButtonEventArgs e) {
        if(e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source) {
            return;
        }

        if(ItemsControl.ContainerFromElement(Plans, source) is DataGridRow { Item: PlanRowViewModel row }
           && row.IsSuitable && row == Plans.SelectedItem) {
            e.Handled = true;
            ConfirmSelection();
        }
    }

    // Замена снимка выбранного плана при проверке не должна возвращать к нему прокрученный список.
    private void KeepSelectedPlanVisible(object sender, RoutedEventArgs e) {
        ScheduleViewportRead();
        if(Plans.SelectedItem is PlanRowViewModel row && _selectedId != row.Plan.UniqueId) {
            _selectedId = row.Plan.UniqueId;
            Dispatcher.InvokeAsync(ScrollToPlan, DispatcherPriority.Loaded);
        }
    }

    // Сообщение об остановке меняет высоту таблицы. Сохраняем на экране лишь уже видимое выделение.
    private void OnPlansResized(object sender, SizeChangedEventArgs e) {
        ScheduleViewportRead();
        if(Plans.SelectedItem is PlanRowViewModel row
           && (e.PreviousSize.Height <= 0 || _viewport.Contains(row.Plan.UniqueId))) {
            Dispatcher.InvokeAsync(ScrollToPlan, DispatcherPriority.Loaded);
        }
    }

    // К моменту выполнения отложенной прокрутки список мог быть отфильтрован повторно.
    private void ScrollToPlan() {
        if(Plans.IsLoaded && Plans.SelectedItem != null) {
            Plans.ScrollIntoView(Plans.SelectedItem);
        }
    }

    // Делегирует проверку доступности и сам переход команде основной кнопки.
    private void ConfirmSelection() {
        if(DataContext is PlanPickerViewModel picker && picker.ConfirmCommand.CanExecute(null)) {
            picker.ConfirmCommand.Execute(null);
        }
    }
}

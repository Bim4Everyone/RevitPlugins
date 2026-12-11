using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

using dosymep.SimpleServices;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Services.Session;
using RevitLintelsManager.Struct;
using RevitLintelsManager.ViewModels;

namespace RevitLintelsManager.Views;

internal partial class ManagerWindow {
    private readonly Func<ManagerDetailsPopover> _detailsFactory;
    private readonly WindowPlatformEvents _platformEvents;
    private readonly Dictionary<ManagerScope, ScrollAnchor> _scrollAnchors = new();
    private ManagerDetailsPopover _detailsPopover;
    private ManagerScope _previousScope;
    private ButtonBase _requestedDetailsButton;
    private DispatcherOperation _restoreScroll;
    private ManagerGroupKey? _selectedGroupKey;
    private ManagerItemKey? _selectedItemKey;
    private ManagerViewModel _viewModel;

    /// <summary>Создаёт немодальное окно с отсоединяемыми платформенными событиями.</summary>
    public ManagerWindow(
        ILoggerService loggerService,
        ISerializationService serializationService,
        WindowPlatformEvents platformEvents,
        ILocalizationService localizationService,
        IUIThemeUpdaterService themeUpdaterService,
        Func<ManagerDetailsPopover> detailsFactory)
        : base(
            loggerService,
            serializationService,
            platformEvents,
            localizationService,
            platformEvents,
            themeUpdaterService) {
        InitializeComponent();
        _detailsFactory = detailsFactory;
        _platformEvents = platformEvents;
        DataContextChanged += OnDataContextChanged;
        RowsList.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnRowButtonClick));
        RowsList.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(OnRowActionChanged));
        PreviewMouseDown += OnDetailsPreviewMouseDown;
        PreviewKeyDown += OnDetailsPreviewKeyDown;
        Deactivated += OnDetailsOwnerChanged;
        LocationChanged += OnDetailsOwnerChanged;
        SizeChanged += OnDetailsOwnerChanged;
        Closing += OnManagerClosing;
        Closed += OnManagerClosed;
        platformEvents.LanguageChanged += OnLanguageChanged;
        platformEvents.UIThemeChanged += OnThemeChanged;
    }

    public override string PluginName => nameof(RevitLintelsManager);
    public override string ProjectConfigName => nameof(ManagerWindow) + "Layout2";

    // Блокирует в том числе системный крестик, пока поток Revit выполняет пакет.
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool EnableWindow(IntPtr windowHandle, bool enable);

    /// <summary>Блокирует или возвращает ввод в исходное окно вместе с его системной рамкой.</summary>
    internal void SetBatchInputEnabled(bool enabled) {
        var handle = new WindowInteropHelper(this).Handle;
        if(handle != IntPtr.Zero) {
            EnableWindow(handle, enabled);
        }

        SetCurrentValue(IsEnabledProperty, enabled);
    }

    // Подключает запросы представления к текущей VM и отсоединяет предыдущую.
    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e) {
        CloseDetails();
        DetachViewModel();
        _viewModel = e.NewValue as ManagerViewModel;
        if(_viewModel is not null) {
            _viewModel.DetailsRequested += ShowDetails;
            _viewModel.DetailsDismissRequested += CloseDetails;
            _viewModel.ProjectionChanging += SaveScrollAnchor;
            _viewModel.ProjectionChanged += ScheduleScrollRestore;
        }
    }

    // Учитывает нажатия кнопок строки мышью и клавиатурой.
    private void OnRowButtonClick(object sender, RoutedEventArgs e) {
        if(e.OriginalSource is not ButtonBase button || _viewModel is null) {
            return;
        }

        MarkRowFromElement(button);
        if(ReferenceEquals(button.Command, _viewModel.ShowInformationCommand)
           || ReferenceEquals(button.Command, _viewModel.ShowWarningsCommand)) {
            _requestedDetailsButton = button;
            Dispatcher.BeginInvoke(
                DispatcherPriority.Input,
                new Action(() => {
                    if(ReferenceEquals(_requestedDetailsButton, button)) {
                        _requestedDetailsButton = null;
                    }
                }));
        }
    }

    private void OnRowsPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) {
        if(e.OriginalSource is DependencyObject source) {
            MarkRowFromElement(source);
        }
    }

    private void OnRowActionChanged(object sender, SelectionChangedEventArgs e) {
        if(e.OriginalSource is ComboBox { IsKeyboardFocusWithin: true } comboBox && e.AddedItems.Count > 0) {
            MarkRowFromElement(comboBox);
        }
    }

    private void MarkRowFromElement(DependencyObject source) {
        if(ItemsControl.ContainerFromElement(RowsList, source) is ListBoxItem { Content: ManagerRowViewModel row }) {
            _viewModel?.MarkCurrentRow(row);
        }
    }

    // Открывает карточку у кнопки или закрывает её при повторном нажатии.
    private void ShowDetails(ManagerDetailsViewModel details) {
        var button = _requestedDetailsButton;
        _requestedDetailsButton = null;
        if(button is null
           || !button.IsLoaded) {
            return;
        }

        bool sameButton = ReferenceEquals(_detailsPopover?.PlacementTarget, button);
        CloseDetails();
        if(sameButton) {
            return;
        }

        var popover = _detailsFactory();
        _detailsPopover = popover;
        popover.PlacementTarget = button;
        popover.Resources.MergedDictionaries.Add(Resources);
        popover.DataContext = details;
        popover.PreviewKeyDown += OnDetailsPreviewKeyDown;
        button.Unloaded += OnDetailsAnchorUnloaded;
        button.DataContextChanged += OnDetailsAnchorChanged;
        ManagerDetailsPopover.SetIsAnchor(button, true);
        try {
            popover.IsOpen = true;
        } catch {
            CloseDetails();
            throw;
        }
    }

    // Гасит карточку при клике вне кнопки и содержимого, сохраняя само действие клика.
    private void OnDetailsPreviewMouseDown(object sender, MouseButtonEventArgs e) {
        if(_detailsPopover is { PlacementTarget.IsMouseOver: false, IsPointerOverContent: false }) {
            CloseDetails();
        }
    }

    // Закрывает карточку по Escape и возвращает клавиатурный фокус на кнопку.
    private void OnDetailsPreviewKeyDown(object sender, KeyEventArgs e) {
        if(e.Key == Key.Escape
           && _detailsPopover?.PlacementTarget is UIElement anchor) {
            CloseDetails();
            anchor.Focus();
            e.Handled = true;
        }
    }

    // Скрывает карточку при смене активного окна или границ менеджера.
    private void OnDetailsOwnerChanged(object sender, EventArgs e) {
        CloseDetails();
    }

    // Не оставляет карточку на месте убранной из списка кнопки.
    private void OnDetailsAnchorUnloaded(object sender, RoutedEventArgs e) {
        CloseDetails();
    }

    // Закрывает карточку, когда виртуализированный контейнер получил другой элемент.
    private void OnDetailsAnchorChanged(object sender, DependencyPropertyChangedEventArgs e) {
        CloseDetails();
    }

    // Закрывает мини-окно также при отменённом штатной сессией Closing главного окна.
    private void OnManagerClosing(object sender, CancelEventArgs e) {
        CloseDetails();
    }

    // Снимает только собственные подписки; native lifecycle остаётся у ManagerSession.
    private void OnManagerClosed(object sender, EventArgs e) {
        CloseDetails();
        _platformEvents.LanguageChanged -= OnLanguageChanged;
        _platformEvents.UIThemeChanged -= OnThemeChanged;
        DataContextChanged -= OnDataContextChanged;
        RowsList.RemoveHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnRowButtonClick));
        RowsList.RemoveHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(OnRowActionChanged));
        PreviewMouseDown -= OnDetailsPreviewMouseDown;
        PreviewKeyDown -= OnDetailsPreviewKeyDown;
        Deactivated -= OnDetailsOwnerChanged;
        LocationChanged -= OnDetailsOwnerChanged;
        SizeChanged -= OnDetailsOwnerChanged;
        _requestedDetailsButton = null;
        DetachViewModel();
    }

    // Отсоединяет представление от VM и отменяет отложенную прокрутку.
    private void DetachViewModel() {
        _restoreScroll?.Abort();
        _restoreScroll = null;
        _scrollAnchors.Clear();
        if(_viewModel is not null) {
            _viewModel.DetailsRequested -= ShowDetails;
            _viewModel.DetailsDismissRequested -= CloseDetails;
            _viewModel.ProjectionChanging -= SaveScrollAnchor;
            _viewModel.ProjectionChanged -= ScheduleScrollRestore;
            _viewModel = null;
        }
    }

    // Запоминает первую видимую строку и её смещение в текущем диапазоне.
    private void SaveScrollAnchor(ManagerScope scope) {
        _previousScope = scope;
        _selectedItemKey = (RowsList.SelectedItem as ManagerItemViewModel)?.Snapshot.Key;
        _selectedGroupKey = (RowsList.SelectedItem as ManagerGroupViewModel)?.Key;
        if(_restoreScroll?.Abort() == true) {
            _restoreScroll = null;
            return;
        }

        var scrollViewer = FindVisualChild<ScrollViewer>(RowsList);
        var viewport = scrollViewer is null
            ? null
            : FindVisualChild<ScrollContentPresenter>(scrollViewer);
        var panel = viewport is null
            ? null
            : FindVisualChild<VirtualizingStackPanel>(viewport);
        if(panel is null
           || scrollViewer.VerticalOffset == 0) {
            _scrollAnchors.Remove(scope);
            return;
        }

        foreach(var container in panel.Children
                    .OfType<ListBoxItem>()) {
            double offset = container.TranslatePoint(new Point(), viewport).Y;
            if(offset + container.ActualHeight <= 0
               || offset >= viewport.ActualHeight) {
                continue;
            }

            if(container.Content is ManagerItemViewModel item) {
                _scrollAnchors[scope] = new ScrollAnchor(item.Snapshot.GroupKey, item.Snapshot.Key, offset);
                return;
            }

            if(container.Content is ManagerGroupViewModel group) {
                _scrollAnchors[scope] = new ScrollAnchor(group.Key, null, offset);
                return;
            }
        }

        _scrollAnchors.Remove(scope);
    }

    // Ожидает применения изменений коллекции к генератору контейнеров.
    private void ScheduleScrollRestore(ManagerScope scope) {
        if(scope == _previousScope
           && (_selectedItemKey.HasValue || _selectedGroupKey.HasValue)) {
            RowsList.SelectedItem = _viewModel.FindVisibleRow(_selectedItemKey, _selectedGroupKey);
        } else if(scope != _previousScope) {
            RowsList.SelectedItem = null;
        }

        if(_detailsPopover?.DataContext is ManagerDetailsViewModel details) {
            var current = _viewModel.UpdateDetails(details);
            if(current is null) {
                CloseDetails();
            } else {
                _detailsPopover.DataContext = current;
            }
        }

        if(IsLoaded) {
            _restoreScroll = Dispatcher.BeginInvoke(
                DispatcherPriority.Loaded,
                new Action(() => {
                    try {
                        RestoreScroll(scope);
                    } finally {
                        _restoreScroll = null;
                    }
                }));
        }
    }

    // Восстанавливает строку по ключу, при её отсутствии пробует заголовок той же группы.
    private void RestoreScroll(ManagerScope scope) {
        var scrollViewer = FindVisualChild<ScrollViewer>(RowsList);
        if(scrollViewer is null) {
            return;
        }

        if(!_scrollAnchors.TryGetValue(scope, out var anchor)) {
            scrollViewer.ScrollToTop();
            return;
        }

        var rows = _viewModel.VisibleRows;
        ManagerRowViewModel row = anchor.ItemKey is ManagerItemKey key
            ? rows
                .OfType<ManagerItemViewModel>()
                .FirstOrDefault(item => item.Snapshot.Key.Equals(key))
            : null;
        double offset = anchor.Offset;
        if(row is null) {
            row = rows
                .OfType<ManagerGroupViewModel>()
                .FirstOrDefault(group => group.Key.Equals(anchor.GroupKey));
            offset = anchor.ItemKey.HasValue
                ? 0
                : anchor.Offset;
        }

        if(row is null) {
            scrollViewer.ScrollToTop();
            return;
        }

        if(RowsList.ItemContainerGenerator.ContainerFromItem(row) is not ListBoxItem) {
            RowsList.ScrollIntoView(row);
            RowsList.UpdateLayout();
        }

        var viewport = FindVisualChild<ScrollContentPresenter>(scrollViewer);
        if(viewport is not null
           && RowsList.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem container) {
            double delta = container.TranslatePoint(new Point(), viewport).Y - offset;
            if(Math.Abs(delta) >= 0.5) {
                scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset + delta);
            }
        }
    }

    // Находит визуальную часть существующего шаблона WPF без обращения к данным модели.
    private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject {
        for(int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++) {
            var child = VisualTreeHelper.GetChild(parent, index);
            if(child is T match) {
                return match;
            }

            var nested = FindVisualChild<T>(child);
            if(nested is not null) {
                return nested;
            }
        }

        return null;
    }

    // Не удерживает сведения строки после recycling или смены положения списка.
    private void OnRowsScrollChanged(object sender, ScrollChangedEventArgs e) {
        if(e.VerticalChange != 0
           || e.HorizontalChange != 0) {
            CloseDetails();
        }
    }

    // Скрывает карточку при прокрутке списка колёсиком, сохраняя маршрутизацию события.
    private void OnRowsPreviewMouseWheel(object sender, MouseWheelEventArgs e) {
        CloseDetails();
    }

    // Переиспользует существующее событие языка платформы, не создавая второй системы локализации.
    private void OnLanguageChanged(CultureInfo language) {
        Dispatcher.BeginInvoke(
            new Action(() => {
                if(_viewModel is { State.IsClosing: false } viewModel) {
                    viewModel.RefreshLocalization();
                }
            }));
    }

    // При смене темы закрывает карточку, чтобы при открытии она получила актуальные ресурсы.
    private void OnThemeChanged(UIThemes theme) {
        Dispatcher.BeginInvoke(
            new Action(() => {
                if(_viewModel is null
                   || _viewModel.State.IsClosing) {
                    return;
                }

                SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
                SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
                CloseDetails();
            }));
    }

    // Закрывает карточку и освобождает кнопку и ссылки на ресурсы окна.
    private void CloseDetails() {
        var popover = _detailsPopover;
        if(popover is null) {
            return;
        }

        _detailsPopover = null;
        if(popover.PlacementTarget is FrameworkElement anchor) {
            anchor.Unloaded -= OnDetailsAnchorUnloaded;
            anchor.DataContextChanged -= OnDetailsAnchorChanged;
            anchor.ClearValue(ManagerDetailsPopover.IsAnchorProperty);
        }

        popover.PreviewKeyDown -= OnDetailsPreviewKeyDown;
        popover.IsOpen = false;
        popover.PlacementTarget = null;
        popover.DataContext = null;
        popover.Resources.MergedDictionaries.Remove(Resources);
    }
}

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace RevitLintelsManager.Views;

/// <summary>Карточка сведений, привязанная к кнопке строки менеджера.</summary>
internal partial class ManagerDetailsPopover {
    public static readonly DependencyProperty IsAnchorProperty = DependencyProperty.RegisterAttached(
        "IsAnchor",
        typeof(bool),
        typeof(ManagerDetailsPopover),
        new PropertyMetadata(false));

    /// <summary>Создаёт карточку и задаёт предпочтительный порядок её размещения.</summary>
    public ManagerDetailsPopover() {
        InitializeComponent();
        CustomPopupPlacementCallback = GetPlacements;
        DetailsSurface.SizeChanged += (_, _) => QueuePointerUpdate();
    }

    public bool IsPointerOverContent => DetailsFrame.IsMouseOver;

    /// <summary>Проверяет, является ли элемент кнопкой открытой карточки.</summary>
    public static bool GetIsAnchor(DependencyObject element) {
        return (bool) element.GetValue(IsAnchorProperty);
    }

    /// <summary>Включает или снимает подсветку кнопки открытой карточки.</summary>
    public static void SetIsAnchor(DependencyObject element, bool value) {
        element.SetValue(IsAnchorProperty, value);
    }

    // Сначала пробует расположение под кнопкой, а при нехватке места — над ней.
    private CustomPopupPlacement[] GetPlacements(Size popupSize, Size targetSize, Point offset) {
        double x = targetSize.Width - popupSize.Width + DetailsFrame.Margin.Right + DetailsPointer.Width / 2;
        return [
            new CustomPopupPlacement(new Point(x, targetSize.Height), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(x, -popupSize.Height), PopupPrimaryAxis.Horizontal)
        ];
    }

    // После появления карточки привязывает указатель к фактической позиции кнопки.
    private void OnOpened(object sender, EventArgs e) {
        QueuePointerUpdate();
    }

    // Убирает внутренний отступ документа, который RichTextBox устанавливает при создании представления.
    private void OnDetailsFieldLoaded(object sender, RoutedEventArgs e) {
        var field = (RichTextBox) sender;
        field.Document.PagePadding = new Thickness();
    }

    // Ожидает размещения Popup после изменения размера содержимого.
    private void QueuePointerUpdate() {
        if(IsOpen) {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(UpdatePointer));
        }
    }

    // Учитывает сдвиг карточки от края экрана и выбирает сторону указателя.
    private void UpdatePointer() {
        if(!IsOpen
           || PlacementTarget is not FrameworkElement anchor
           || PresentationSource.FromVisual(anchor) is null
           || PresentationSource.FromVisual(DetailsSurface) is null) {
            return;
        }

        var center = new Point(anchor.ActualWidth / 2, anchor.ActualHeight / 2);
        var localAnchor = DetailsSurface.PointFromScreen(anchor.PointToScreen(center));
        bool isAbove = localAnchor.Y > DetailsSurface.ActualHeight / 2;
        double left = DetailsFrame.Margin.Left + DetailsFrame.CornerRadius.TopLeft;
        double right = DetailsSurface.ActualWidth
                       - DetailsFrame.Margin.Right
                       - DetailsFrame.CornerRadius.TopRight
                       - DetailsPointer.Width;
        Canvas.SetLeft(DetailsPointer, Math.Max(left, Math.Min(right, localAnchor.X - DetailsPointer.Width / 2)));
        Canvas.SetTop(
            DetailsPointer,
            isAbove
                ? DetailsSurface.ActualHeight - DetailsFrame.Margin.Bottom
                : DetailsFrame.Margin.Top - DetailsPointer.Height);
        DetailsPointerRotation.Angle = isAbove
            ? 180
            : 0;
    }
}

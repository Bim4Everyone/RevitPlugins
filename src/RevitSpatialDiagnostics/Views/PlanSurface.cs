using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

using RevitSpatialDiagnostics.Models;
using RevitSpatialDiagnostics.Services.Graphics;

namespace RevitSpatialDiagnostics.Views;

/// <summary>Прозрачная поверхность плана с владельцем Revit. Не активируется и пропускает ввод на чертёж.</summary>
internal sealed class PlanSurface : IDisposable {
    private const int Popup = unchecked((int) 0x80000000);
    private const int ToolWindow = 0x80;
    private const int ExtendedStyle = -20;
    private const int Topmost = 8;
    private const uint PreviousWindow = 3;
    private const uint KeepOrder = 4;
    private const int Disabled = 0x08000000;
    private const int NoActivate = 0x08000000;
    private const int Transparent = 0x20;
    private const uint ShowWithoutActivation = 0x250;
    private HwndSource? _source;
    private IntPtr _parent;
    private PlanProjection _view;
    private PlanGeometry? _geometry;
    private Action? _invalidate;

    /// <summary>Устанавливает кадр поверх модели, оставаясь под окнами и диалогами Revit.</summary>
    public void Show(IntPtr parent, PlanProjection view, PlanGeometry geometry, MarkerImages images) {
        if(parent == IntPtr.Zero || geometry.Bounds.IsEmpty || !(view.Pixel > 0) || double.IsInfinity(view.Pixel)) {
            Hide();
            return;
        }

        if(parent != _parent || _source is not { IsDisposed: false }) {
            Dispose();
            _source = CreateSource(parent);
            _parent = parent;
        }

        if(_geometry == geometry && view.Matches(_view) && Volatile.Read(ref _invalidate) != null) {
            return;
        }

        var drawing = PlanDrawing.Draw(geometry, view, images);
        Position(_source, parent, view.Window);
        var matrix = _source.CompositionTarget.TransformFromDevice;
        drawing.Transform = new MatrixTransform(matrix);
        _source.RootVisual = drawing;
        _geometry = geometry;
        _view = view;
        var dispatcher = _source.Dispatcher;
        Interlocked.Exchange(ref _invalidate, () => PostHide(dispatcher, drawing));
    }

    /// <summary>Поток отрисовки Revit только ставит снятие старого кадра в очередь WPF.</summary>
    public void CameraChanged() {
        Interlocked.Exchange(ref _invalidate, null)?.Invoke();
    }

    /// <summary>Сразу убирает рисунок при смене плана или выборе строки без геометрии.</summary>
    public void Hide() {
        Interlocked.Exchange(ref _invalidate, null);
        _geometry = null;
        if(_source is { IsDisposed: false, RootVisual: not null }) {
            ShowWindow(_source.Handle, 0);
            _source.RootVisual = null;
        }
    }

    /// <inheritdoc />
    public void Dispose() {
        Hide();
        _source?.Dispose();
        _source = null;
        _parent = IntPtr.Zero;
    }

    // Запоздалое уведомление от предыдущего кадра не может скрыть новый.
    private void PostHide(Dispatcher dispatcher, DrawingVisual drawing) {
        dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => {
            if(_source is { IsDisposed: false } && _source.RootVisual == drawing) {
                Hide();
            }
        }));
    }

    // Для прозрачности дочернего HWND нужна поддержка в манифесте хоста. Здесь достаточно владельца.
    private static HwndSource CreateSource(IntPtr parent) {
        var parameters = new HwndSourceParameters(nameof(PlanSurface)) {
            ParentWindow = parent,
            WindowStyle = Popup | Disabled,
            ExtendedWindowStyle = NoActivate | Transparent | ToolWindow,
            UsesPerPixelTransparency = true,
            TreatAsInputRoot = false
        };
        var source = new HwndSource(parameters);
        if(!source.CompositionTarget.UsesPerPixelOpacity) {
            source.Dispose();
            throw new InvalidOperationException(nameof(HwndSourceParameters.UsesPerPixelTransparency));
        }

        source.CompositionTarget.BackgroundColor = Colors.Transparent;
        return source;
    }

    // Ставим поверхность непосредственно перед Revit, оставляя диалоги и другие приложения выше.
    private static void Position(HwndSource source, IntPtr parent, Rect area) {
        var above = GetWindow(parent, PreviousWindow);
        uint flags = ShowWithoutActivation;
        if(above == source.Handle) {
            flags |= KeepOrder;
        } else if(above != IntPtr.Zero && (GetWindowLong(above, ExtendedStyle) & Topmost) != 0) {
            above = IntPtr.Zero;
        }

        if(!SetWindowPos(source.Handle, above, (int) area.X, (int) area.Y,
               (int) area.Width, (int) area.Height, flags)) {
            throw new System.ComponentModel.Win32Exception();
        }
    }

    // Скрывает прежнее содержимое до перерисовки WPF.
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    // Возвращает соседнее окно в порядке отрисовки.
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    // Определяет границу группы окон, закреплённых поверх всех остальных.
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int field);

    // Положение и размер получены от UIView в физических пикселях экрана.
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}

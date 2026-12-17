using System.Windows;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Проекция точек модели в физические пиксели области чертежа на плане этажа.</summary>
internal readonly struct PlanProjection {
    /// <summary>Сохраняет центр и оси вида, включая поворот плана относительно координат проекта.</summary>
    public PlanProjection(Rect window, Point first, Point second, Vector up) {
        Window = window;
        Center = first + (second - first) / 2;
        Up = up;
        Right = new Vector(up.Y, -up.X);
        Pixel = Math.Abs((second - first) * Right) / window.Width;
    }

    public Rect Window { get; }
    public Point Center { get; }
    public Vector Up { get; }
    public Vector Right { get; }
    public double Pixel { get; }

    /// <summary>Возвращает точку относительно левого верхнего угла, не зависящую от DPI окна WPF.</summary>
    public Point Project(Point point) {
        var offset = (point - Center) / Pixel;
        return new Point(Window.Width / 2 + offset * Right, Window.Height / 2 - offset * Up);
    }

    /// <summary>Сдвиг, поворот, изменение масштаба или размера окна требуют нового кадра.</summary>
    public bool Matches(PlanProjection other) {
        return Window == other.Window && Center == other.Center && Up == other.Up && Pixel == other.Pixel;
    }
}

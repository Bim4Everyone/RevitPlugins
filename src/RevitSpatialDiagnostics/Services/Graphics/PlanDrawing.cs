using System.Windows;
using System.Windows.Media;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services.Graphics;

/// <summary>Повторяет контур и метки текущего плана поверх штриховок без заливки самого плана.</summary>
internal static class PlanDrawing {
    /// <summary>Использует ту же сетку и те же растровые знаки, что и нативная графика.</summary>
    public static DrawingVisual Draw(PlanGeometry geometry, PlanProjection view, MarkerImages images) {
        var visual = new DrawingVisual { Clip = new RectangleGeometry(new Rect(view.Window.Size)) };
        var mesh = new PlanMesh(geometry, view.Pixel);
        using var canvas = visual.RenderOpen();
        foreach(var layer in mesh.Triangles.GroupBy(triangle => triangle.Ink)) {
            var brush = new SolidColorBrush(PlanColors.GetColor(layer.Key));
            var shape = CreateShape(layer, view);
            canvas.DrawGeometry(brush, null, shape);
        }

        foreach(var marker in geometry.Markers) {
            var center = view.Project(marker.Center);
            var image = images.GetImage(marker);
            double x = Math.Round(center.X) - image.PixelWidth / 2;
            double y = Math.Round(center.Y) - image.PixelHeight / 2;
            canvas.DrawImage(image, new Rect(x, y, image.PixelWidth, image.PixelHeight));
        }

        return visual;
    }

    // Все треугольники слоя заливаются вместе, чтобы их общие рёбра не давали белых швов.
    private static StreamGeometry CreateShape(IEnumerable<PlanTriangle> triangles, PlanProjection view) {
        var shape = new StreamGeometry { FillRule = FillRule.Nonzero };
        using(var path = shape.Open()) {
            foreach(var triangle in triangles) {
                path.BeginFigure(view.Project(triangle.A), true, true);
                path.LineTo(view.Project(triangle.B), false, false);
                path.LineTo(view.Project(triangle.C), false, false);
            }
        }

        shape.Freeze();
        return shape;
    }
}

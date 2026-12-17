using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Media.Imaging;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services.Graphics;

/// <summary>Файлы номерных меток одного сеанса. Цвет фона зарезервирован Revit для прозрачности.</summary>
internal sealed class MarkerImages : IDisposable {
    private const int ImageSize = 100;
    private const float BadgeCenter = -15;
    private const float BadgeSide = 20;
    private const float BadgeRadius = 5;
    private static readonly Color _normal = Color.FromArgb(195, 104, 13);
    private static readonly Color _selected = Color.FromArgb(214, 35, 72);
    private static readonly Color _transparent = Color.FromArgb(0, 128, 128);
    private readonly Dictionary<string, BitmapSource> _images = [];
    private readonly Dictionary<string, string> _paths = [];
    private readonly string _directory = CreateDirectoryName();

    /// <summary>Получает BMP с тремя уголками вокруг стыка и номером слева вверху.</summary>
    public string GetPath(PlanMarker marker) {
        string key = GetKey(marker);
        if(!_paths.TryGetValue(key, out string path)) {
            Directory.CreateDirectory(_directory);
            path = Path.Combine(_directory, key + ".bmp");
            _images[key] = Draw(marker, path);
            _paths.Add(key, path);
        }

        return path;
    }

    /// <summary>Берёт то же изображение из памяти без повторного открытия файла, занятого Revit.</summary>
    public BitmapSource GetImage(PlanMarker marker) {
        string key = GetKey(marker);
        if(!_images.TryGetValue(key, out var image)) {
            image = Draw(marker, null);
            _images.Add(key, image);
        }

        return image;
    }

    /// <inheritdoc />
    public void Dispose() {
        foreach(string path in _paths.Values) {
            File.Delete(path);
        }

        _images.Clear();
        _paths.Clear();
        if(Directory.Exists(_directory)) {
            Directory.Delete(_directory);
        }
    }

    // Не смешивает изображения двух окон или двух загруженных копий команды.
    private static string CreateDirectoryName() {
        string id = Guid.NewGuid().ToString("N");
        return Path.Combine(Path.GetTempPath(), nameof(RevitSpatialDiagnostics), id);
    }

    // Для каждого номера хранятся отдельные изображения двух состояний.
    private static string GetKey(PlanMarker marker) {
        return $"{marker.Number}_{marker.Selected}";
    }

    // Копирует пиксели до освобождения GDI и заменяет ключ прозрачности на нулевой альфа-канал.
    private static BitmapSource ToImage(Bitmap bitmap) {
        bitmap.MakeTransparent(_transparent);
        var bounds = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try {
            var image = BitmapSource.Create(
                data.Width, data.Height, 96, 96, System.Windows.Media.PixelFormats.Bgra32,
                null, data.Scan0, data.Stride * data.Height, data.Stride);
            image.Freeze();
            return image;
        } finally {
            bitmap.UnlockBits(data);
        }
    }

    // Одинаковый холст сохраняет привязку к центру стыка при любом номере и состоянии.
    private static BitmapSource Draw(PlanMarker marker, string? path) {
        using var bitmap = new Bitmap(ImageSize, ImageSize, PixelFormat.Format24bppRgb);
        using(var canvas = System.Drawing.Graphics.FromImage(bitmap)) {
            canvas.Clear(_transparent);
            canvas.TranslateTransform(ImageSize / 2f, ImageSize / 2f);
            canvas.PixelOffsetMode = PixelOffsetMode.Half;
            DrawMarker(canvas, marker);
        }

        if(path != null) {
            bitmap.Save(path, ImageFormat.Bmp);
        }

        return ToImage(bitmap);
    }

    // Положение уголков и номера одинаково для обоих состояний. Белая обводка отделяет их от штриховок.
    private static void DrawMarker(System.Drawing.Graphics canvas, PlanMarker marker) {
        var ink = marker.Selected ? _selected : _normal;
        using var corners = new GraphicsPath();
        using var badge = new GraphicsPath();
        AddCorners(corners);
        AddBadge(badge);
        using var halo = new Pen(Color.White, 5.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var stroke = new Pen(ink, 2.25f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var outline = new Pen(ink, 2);
        using var color = new SolidBrush(ink);

        // Цвет прозрачности BMP не должен смешиваться с краями белой обводки.
        canvas.SmoothingMode = SmoothingMode.None;
        canvas.DrawPath(halo, corners);
        canvas.DrawPath(halo, badge);
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        canvas.DrawPath(stroke, corners);
        canvas.FillPath(marker.Selected ? color : Brushes.White, badge);
        canvas.DrawPath(outline, badge);
        DrawNumber(canvas, marker.Number, marker.Selected ? Brushes.White : color);
    }

    // Три копии правого верхнего уголка обрамляют квадрат 28 × 28 пикселей с открытым центром.
    private static void AddCorners(GraphicsPath corners) {
        using var corner = new GraphicsPath();
        corner.AddLine(5, -14, 10, -14);
        corner.AddArc(6, -14, 8, 8, 270, 90);
        corner.AddLine(14, -10, 14, -5);
        using var turn = new Matrix();
        turn.Rotate(90);
        corners.AddPath(corner, false);
        for(int i = 1; i < 3; i++) {
            corner.Transform(turn);
            corners.AddPath(corner, false);
        }
    }

    // Скруглённая плашка занимает место четвёртого уголка.
    private static void AddBadge(GraphicsPath badge) {
        const float diameter = 2 * BadgeRadius;
        const float start = BadgeCenter - BadgeSide / 2;
        const float end = start + BadgeSide - diameter;
        badge.AddArc(start, start, diameter, diameter, 180, 90);
        badge.AddArc(end, start, diameter, diameter, 270, 90);
        badge.AddArc(end, end, diameter, diameter, 0, 90);
        badge.AddArc(start, end, diameter, diameter, 90, 90);
        badge.CloseFigure();
    }

    // Длинный номер сжимаем только по ширине, сохраняя размер плашки и высоту цифр.
    private static void DrawNumber(System.Drawing.Graphics canvas, string number, Brush brush) {
        using var family = new FontFamily("Segoe UI");
        using var text = new GraphicsPath();
        using var format = StringFormat.GenericTypographic;
        text.AddString(number, family, (int) FontStyle.Bold, 13.5f, PointF.Empty, format);
        var bounds = text.GetBounds();
        float scale = Math.Min(1, (BadgeSide - 4) / bounds.Width);
        float x = BadgeCenter - (bounds.X + bounds.Width / 2) * scale;
        float y = BadgeCenter - (bounds.Y + bounds.Height / 2);
        using var transform = new Matrix(scale, 0, 0, 1, x, y);
        text.Transform(transform);
        canvas.FillPath(brush, text);
    }
}

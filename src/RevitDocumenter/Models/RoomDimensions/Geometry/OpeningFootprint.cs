using System;

using Autodesk.Revit.DB;

namespace RevitDocumenter.Models.RoomDimensions.Geometry;

/// <summary>
/// Проекция проёма на план. Полотно и дуга открывания проверяются отдельно.
/// </summary>
internal readonly struct OpeningFootprint {
    public OpeningFootprint(ElementId wallId, Point2D center, Point2D axis, double width, double depth, bool isWindow) {
        IsWindow = isWindow;
        WallId = wallId;
        Center = center;
        Axis = axis;
        HalfWidth = width / 2;
        HalfDepth = depth / 2;
    }

    public ElementId WallId { get; }
    public bool IsWindow { get; }
    public Point2D Center { get; }
    public Point2D Axis { get; }
    public double Width => HalfWidth * 2;
    public double Depth => HalfDepth * 2;
    private double HalfWidth { get; }
    private double HalfDepth { get; }

    public bool Contains(Point2D point, double tolerance) {
        var delta = point - Center;
        return Math.Abs(delta.Dot(Axis)) <= HalfWidth + tolerance
               && Math.Abs(delta.Cross(Axis)) <= HalfDepth + tolerance;
    }

    public bool Intersects(Segment2D line, double tolerance) {
        // Для отрезка и прямоугольника достаточно проверить проекции на три нормали.
        var delta = line.Midpoint - Center;
        var half = (line.End - line.Start) * 0.5;
        var normal = line.Direction.PerpendicularLeft();
        return Math.Abs(delta.Dot(Axis)) <= HalfWidth + Math.Abs(half.Dot(Axis)) + tolerance
               && Math.Abs(delta.Cross(Axis)) <= HalfDepth + Math.Abs(half.Cross(Axis)) + tolerance
               && Math.Abs(delta.Dot(normal)) <= HalfWidth * Math.Abs(Axis.Dot(normal))
                   + HalfDepth * Math.Abs(Axis.Cross(normal)) + tolerance;
    }
}

using System.Collections.Generic;
using System.Windows;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Габариты в координатах проекта. Для разделителя с известным уровнем достаточно проекции.</summary>
internal readonly struct RoomBounds(Rect area, double bottom, double top) {
    public Rect Area { get; } = area;
    public double Bottom { get; } = bottom;
    public double Top { get; } = top;

    /// <summary>Если Revit не дал габариты, ищем по проекции доступных сегментов без отсечения по высоте.</summary>
    public static RoomBounds? FromBoundary(IReadOnlyList<BoundaryPart> parts) {
        var area = Rect.Empty;
        foreach(var part in parts) {
            area.Union(part.GetBounds());
            foreach(var point in part.Sketch ?? []) {
                area.Union(point);
            }
        }

        return area.IsEmpty ? null : new RoomBounds(area, double.MinValue, double.MaxValue);
    }

    /// <summary>Исключает помещения на других этажах при касании стены и перекрытия по высоте.</summary>
    public bool Intersects(RoomBounds other, bool sameLevel) {
        if(!Area.IntersectsWith(other.Area)) {
            return false;
        }

        if(sameLevel) {
            return true;
        }

        if(Top == Bottom || other.Top == other.Bottom) {
            return Bottom <= other.Top && other.Bottom <= Top;
        }

        return Bottom < other.Top && other.Bottom < Top;
    }
}

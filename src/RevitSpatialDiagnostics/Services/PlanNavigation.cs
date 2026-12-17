using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;

using dosymep.Revit;

using RevitSpatialDiagnostics.Models;

using Point = System.Windows.Point;

namespace RevitSpatialDiagnostics.Services;

/// <summary>Подбирает и открывает существующий план. Не изменяет вид, обрезку или выделение.</summary>
internal sealed class PlanNavigation(RevitRepository repository) {
    private const double JointViewMillimeters = 1000;
    private readonly RevitRepository _repository = repository;

    /// <summary>Возвращает только планы нужного уровня и стадии с доступной целью.</summary>
    public IReadOnlyList<PlanChoice> GetPlans(Room room, SpatialItem item, PlanRequest request) {
        var target = GetTarget(item, request);
        using var views = new FilteredElementCollector(_repository.Document);
        return views
            .OfClass(typeof(ViewPlan))
            .Cast<ViewPlan>()
            .Where(view => Matches(view, room) && Contains(view, target))
            .Select(view => new PlanChoice(view.UniqueId, view.Name))
            .OrderBy(plan => plan.Name)
            .ToList();
    }

    /// <summary>Ограничивает вывод маркеров текущим планом помещения.</summary>
    public static bool Matches(ViewPlan view, Room room) {
        if(view.IsTemplate || view.ViewType != ViewType.FloorPlan || view.GenLevel?.Id != room.LevelId) {
            return false;
        }

        var phase = RevitRepository.GetPhase(room);
        var viewPhase = view.GetParamValueOrDefault(BuiltInParameter.VIEW_PHASE, ElementId.InvalidElementId);
        return phase == ElementId.InvalidElementId || phase == viewPhase;
    }

    /// <summary>Повторно проверяет назначение, активирует вид и вписывает цель с полями.</summary>
    public bool TryZoom(Room room, SpatialItem item, PlanRequest request, PlanChoice choice) {
        var target = GetTarget(item, request);
        if(_repository.Document.GetElement(choice.UniqueId) is not ViewPlan plan
           || !Matches(plan, room) || !Contains(plan, target)) {
            return false;
        }

        var ui = _repository.ActiveUiDocument;
        if(ui.ActiveView.Id != plan.Id) {
            ui.ActiveView = plan;
        }

        if(!_repository.IsActive || !plan.IsValidObject || ui.ActiveView.Id != plan.Id) {
            return false;
        }

        using var viewport = ui.GetActiveUIView();
        if(viewport == null || viewport.ViewId != plan.Id) {
            return false;
        }

        // Для точечного дефекта оставляем по полметра с каждой стороны даже при микроскопическом зазоре.
        double minimum = request.Issue?.Finding?.Kind is ContourIssueKind.Gap or ContourIssueKind.Crossing
            ? UnitUtils.ConvertToInternalUnits(JointViewMillimeters / 2, UnitTypeId.Millimeters)
            : 1.5;
        Zoom(viewport, plan, target, minimum);
        return true;
    }

    // Для разрыва нужны оба конца, для совпадения — вся дуга, для общего обзора — все петли.
    private static IReadOnlyList<Point> GetTarget(SpatialItem item, PlanRequest request) {
        if(request.Issue?.Finding is ContourFinding finding) {
            return finding.Target.Draw();
        }

        return item.Boundary
            .SelectMany(part => part.Draw())
            .ToList();
    }

    // Проверяет действительную форму обрезки в координатах модели.
    private static bool Contains(ViewPlan view, IReadOnlyList<Point> target) {
        if(!view.CropBoxActive) {
            return true;
        }

        using var manager = view.GetCropRegionShapeManager();
        var shapes = manager
            .GetCropShape()
            .Select(loop => loop
                .Select(curve => curve.GetEndPoint(0))
                .ToList())
            .ToList();
        foreach(var point in target) {
            if(!shapes.Any(shape => Inside(point, shape))) {
                return false;
            }
        }

        return true;
    }

    // Луч вправо меняет чётность при пересечении каждой стороны многоугольника.
    private static bool Inside(Point point, IReadOnlyList<XYZ> shape) {
        bool inside = false;
        for(int i = 0; i < shape.Count; i++) {
            var a = shape[i];
            var b = shape[(i + 1) % shape.Count];
            if((a.Y > point.Y) != (b.Y > point.Y)
               && point.X < a.X + (point.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y)) {
                inside = !inside;
            }
        }

        return inside;
    }

    // Измеряет цель вдоль осей плана. Высота уровня приведена к началу проекта.
    private static void Zoom(UIView viewport, ViewPlan plan, IReadOnlyList<Point> target, double minimum) {
        var right = plan.RightDirection;
        var up = plan.UpDirection;
        var bounds = Rect.Empty;
        foreach(var point in target) {
            bounds.Union(new Point(point.X * right.X + point.Y * right.Y, point.X * up.X + point.Y * up.Y));
        }

        double half = Math.Max(minimum, 0.65 * Math.Max(bounds.Width, bounds.Height));
        var center = right * (bounds.X + bounds.Width / 2) + up * (bounds.Y + bounds.Height / 2);
        center += XYZ.BasisZ * plan.GenLevel.ProjectElevation;
        var diagonal = (right + up) * half;
        viewport.ZoomAndCenterRectangle(center - diagonal, center + diagonal);
    }
}

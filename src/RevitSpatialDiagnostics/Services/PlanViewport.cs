using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

using dosymep.Revit;

using RevitSpatialDiagnostics.Models;

using Point = System.Windows.Point;

namespace RevitSpatialDiagnostics.Services;

/// <summary>Приближает только указанную геометрию уже активного плана.</summary>
internal static class PlanViewport {
    private const double JointViewMillimeters = 1000;

    /// <summary>Возвращает false, если окно плана ещё не создано после смены вида.</summary>
    public static bool TryZoom(UIDocument ui, ViewPlan plan, SpatialItem item, PlanRequest request) {
        var target = GetTarget(item, request);
        if(target.Count == 0) {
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

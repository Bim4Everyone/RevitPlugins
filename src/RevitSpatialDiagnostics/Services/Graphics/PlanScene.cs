using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;

using RevitSpatialDiagnostics.Models;

using Point = System.Windows.Point;

namespace RevitSpatialDiagnostics.Services.Graphics;

/// <summary>Графические ресурсы одного снимка и одного вида, защищённые сервером от одновременной замены.</summary>
internal sealed class PlanScene : IDisposable {
    public const double LayerStep = 0.001;
    private const double TopMargin = 0.01;
    private readonly List<PlanBatch> _batches = [];
    private readonly PlanGeometry _geometry;
    private readonly Point _origin;
    private readonly double _elevation;
    private double _pixel;
    private Vector _up;
    private Point? _eye;
    private Vector _offset;
    private Size _size;

    /// <summary>Создаёт сцену в координатах проекта без обращения к контексту графического устройства.</summary>
    public PlanScene(PlanGeometry geometry, double cutElevation) {
        _geometry = geometry;
        _origin = geometry.Bounds.Location;
        _elevation = GetBoundaryElevation(cutElevation);
    }

    /// <summary>Возвращает габариты контура и ближайших условных знаков для отсечения.</summary>
    public Outline GetBounds() {
        var box = _geometry.Bounds;

        double padding = Math.Max(0.01, _pixel * 64);
        var min = new XYZ(box.Left - padding, box.Top - padding, _elevation);
        var max = new XYZ(box.Right + padding, box.Bottom + padding, _elevation + TopMargin);
        return new Outline(min, max);
    }

    /// <summary>Положение камеры применяет Revit. Размер знаков зависит только от масштаба и поворота.</summary>
    public void Render(Action? cameraChanged) {
        using var camera = DrawContext.GetCamera();
        using var viewport = DrawContext.GetViewRectangle();
        int width = Math.Abs(viewport.Right - viewport.Left);
        if(width == 0 || camera.HorizontalExtent <= 0 || DrawContext.IsInterrupted()) {
            return;
        }

        double pixel = camera.HorizontalExtent / width;
        var direction = camera.UpDirection;
        var up = new Vector(direction.X, direction.Y);
        if(up.LengthSquared < 1e-12) {
            return;
        }

        up.Normalize();
        var eye = camera.EyePosition;
        var position = new Point(eye.X, eye.Y);
        var offset = new Vector(camera.HorizontalOffset, camera.VerticalOffset);
        var size = new Size(width, Math.Abs(viewport.Bottom - viewport.Top));
        double tolerance = pixel * pixel * 0.01;
        if(_eye is Point previous && (size != _size || (position - previous).LengthSquared > tolerance
           || (offset - _offset).LengthSquared > tolerance || !SameScale(pixel, up))) {
            cameraChanged?.Invoke();
        }

        _size = size;
        _eye = position;
        _offset = offset;
        if(!Prepare(pixel, up)) {
            return;
        }

        var origin = new XYZ(_origin.X, _origin.Y, _elevation);
        using var placement = Transform.CreateTranslation(origin);
        Submit(placement);
    }

    /// <inheritdoc />
    public void Dispose() {
        ClearBatches();
    }

    // Линии остаются под секущей плоскостью при любом положении камеры.
    private static double GetBoundaryElevation(double cutElevation) {
        return cutElevation - TopMargin;
    }

    // Сбрасывает преобразование даже при прерывании кадра или ошибке графического устройства.
    private void Submit(Transform placement) {
        DrawContext.SetWorldTransform(placement);
        try {
            foreach(var batch in _batches) {
                if(DrawContext.IsInterrupted()) {
                    break;
                }

                batch.Submit();
            }
        } finally {
            using var identity = Transform.Identity;
            DrawContext.SetWorldTransform(identity);
        }
    }

    // Шум координат при перерисовке того же плана не должен убирать неподвижный кадр.
    private bool SameScale(double pixel, Vector up) {
        return Math.Abs(pixel - _pixel) <= _pixel * 1e-8 && (up - _up).LengthSquared < 1e-16;
    }

    // Панорамирование не меняет ни масштаб, ни направление, поэтому использует уже загруженные буферы.
    private bool Prepare(double pixel, Vector up) {
        if(_batches.Count > 0 && SameScale(pixel, up) && _batches.All(batch => batch.IsValid())) {
            return true;
        }

        ClearBatches();
        var mesh = new PlanMesh(_geometry, pixel);
        try {
            for(int start = 0; start < mesh.Triangles.Count; start += PlanBatch.Limit) {
                if(DrawContext.IsInterrupted()) {
                    ClearBatches();
                    return false;
                }

                _batches.Add(new PlanBatch(mesh.Triangles, start, _origin));
            }
        } catch {
            ClearBatches();
            throw;
        }

        _up = up;
        _pixel = pixel;
        return true;
    }

    // Не оставляет в памяти ресурсы предыдущей камеры.
    private void ClearBatches() {
        foreach(var batch in _batches) {
            batch.Dispose();
        }

        _batches.Clear();
    }
}

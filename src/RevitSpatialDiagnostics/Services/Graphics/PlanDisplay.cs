using System;
using System.Diagnostics;

using Autodesk.Revit.DB;

using dosymep.Revit;

using RevitSpatialDiagnostics.Models;
using RevitSpatialDiagnostics.Views;

using Point = System.Windows.Point;
using Rect = System.Windows.Rect;
using Vector = System.Windows.Vector;

namespace RevitSpatialDiagnostics.Services.Graphics;

/// <summary>Согласует независимые слои плана. Номерами владеет сеанс до завершающего Idling.</summary>
internal sealed class PlanDisplay(RevitRepository repository, PlanGraphicsServer graphics, PlanHalftone halftone) {
    private readonly RevitRepository _repository = repository;
    private readonly PlanGraphicsServer _graphics = graphics;
    private readonly PlanMarkers _markers = new();
    private readonly PlanSurface _surface = new();
    private PlanGeometry? _geometry;
    private PlanCrop? _crop;
    private SpatialItem? _displayed;
    private ContourIssue? _selected;
    private bool _failed;

    public PlanHalftone Halftone { get; } = halftone;
    public bool Failed => _graphics.Failed || _failed;

    /// <summary>Обновляет нативную графику и проверяет проекцию неподвижного плана.</summary>
    public void Show(ViewPlan? plan, SpatialItem? item, ContourIssue? selected, PlanCrop? crop) {
        if(_displayed != item || _selected != selected || _crop != crop) {
            _geometry = item == null || item.Boundary.Count == 0 || crop == null
                ? null
                : new PlanGeometry(item, selected, crop);
            _crop = crop;
            _displayed = item;
            _selected = selected;
        }

        _graphics.CameraChanged ??= _surface.CameraChanged;
        bool changed = false;
        _failed = false;
        try {
            changed = plan == null ? _graphics.Clear() : _graphics.Show(plan, _geometry);
        } catch(Exception error) {
            _graphics.Hide();
            Report(error);
        }

        try {
            changed |= plan == null ? _markers.Clear() : _markers.Show(plan, _geometry);
        } catch(Exception error) {
            Report(error);
        }

        if(changed && _repository.IsActive) {
            RefreshView();
        }

        try {
            ShowSurface(plan);
        } catch(Exception error) {
            _surface.Hide();
            Report(error);
        }
    }

    /// <summary>Немедленно запрещает отрисовку контура без обращения к API из WPF.</summary>
    public void Hide() {
        _surface.Hide();
        _graphics.Hide();
    }

    /// <summary>Снимает знаки старого плана до перехода, не затрагивая другие плагины.</summary>
    public void Leave() {
        Hide();
        try {
            if(_repository.Document.IsValidObject) {
                _markers.Clear();
            }
        } catch(Exception error) {
            Report(error);
        }

        Halftone.Restore();
    }

    /// <summary>Освобождает нативные ресурсы и BMP после удаления контролов.</summary>
    public void Close() {
        try {
            _graphics.CameraChanged = null;
            _graphics.Unregister();
            if(_repository.IsActive) {
                _repository.ActiveUiDocument.UpdateAllOpenViews();
            }
        } finally {
            _surface.Dispose();
            _markers.Dispose();
        }
    }

    // Ошибка обновления нативного вида не отменяет показ на независимой поверхности.
    private void RefreshView() {
        try {
            _repository.ActiveUiDocument.RefreshActiveView();
        } catch(Exception error) {
            Report(error);
        }
    }

    // Координаты UIView читаются только в Idling. В потоке отрисовки обращения к документу нет.
    private void ShowSurface(ViewPlan? plan) {
        if(plan == null || _geometry == null || !_repository.IsActive) {
            _surface.Hide();
            return;
        }

        using var view = _repository.ActiveUiDocument.GetActiveUIView();
        if(view == null || view.ViewId != plan.Id) {
            _surface.Hide();
            return;
        }

        using var area = view.GetWindowRectangle();
        var corners = view.GetZoomCorners();
        if(area.Right <= area.Left || area.Bottom <= area.Top || corners.Count != 2) {
            _surface.Hide();
            return;
        }

        var window = new Rect(area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top);
        var first = new Point(corners[0].X, corners[0].Y);
        var second = new Point(corners[1].X, corners[1].Y);
        var up = plan.UpDirection;
        var projection = new PlanProjection(window, first, second, new Vector(up.X, up.Y));
        _surface.Show(_repository.MainWindowHandle, projection, _geometry, _markers.Images);
    }

    // Ошибка одного слоя не прерывает показ другого.
    private void Report(Exception error) {
        _failed = true;
        Trace.TraceError(error.ToString());
    }
}

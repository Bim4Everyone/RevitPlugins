using System;
using System.Diagnostics;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;

using dosymep.Revit;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services.Graphics;

/// <summary>Сервер одного окна. Смена данных не может освободить буферы в середине RenderScene.</summary>
internal sealed class PlanGraphicsServer : IDirectContext3DServer {
    private readonly Guid _id = Guid.NewGuid();
    private readonly object _sync = new();
    private PlanScene? _scene;
    private Document? _document;
    private long _viewId;
    private PlanGeometry? _geometry;
    private volatile bool _visible;
    private volatile bool _failed;
    private bool _registered;

    public bool Failed => _failed;
    public Action? CameraChanged { get; set; }

    /// <summary>Заменяет сцену только при смене вида, объекта или активной проблемы.</summary>
    public bool Show(ViewPlan plan, PlanGeometry? geometry) {
        if(geometry == null || geometry.Bounds.IsEmpty) {
            return Clear();
        }

        long viewId = plan.Id.GetIdValue();
        if(_visible && _geometry == geometry && _viewId == viewId && plan.Document.Equals(_document)) {
            return false;
        }

        if(!_registered) {
            Register();
        }

        var scene = new PlanScene(geometry, GetCutElevation(plan));
        lock(_sync) {
            _scene?.Dispose();
            _scene = scene;
            _viewId = viewId;
            _document = plan.Document;
            _geometry = geometry;
            _failed = false;
            _visible = true;
        }

        return true;
    }

    /// <summary>Мгновенно запрещает показ из WPF или события смены вида без вызова Revit API.</summary>
    public void Hide() {
        _visible = false;
    }

    /// <summary>Освобождает ресурсы в контексте Revit и сообщает о необходимости обновить вид.</summary>
    public bool Clear() {
        _visible = false;
        lock(_sync) {
            bool changed = _scene != null;
            _scene?.Dispose();
            _scene = null;
            _document = null;
            _geometry = null;
            _failed = false;
            return changed;
        }
    }

    /// <summary>При закрытии удаляет только свой идентификатор из актуального списка Revit.</summary>
    public void Unregister() {
        Clear();
        if(!_registered) {
            return;
        }

        var service = GetService();
        if(service.IsRegisteredServerId(_id)) {
            var active = service
                .GetActiveServerIds()
                .ToList();
            if(active.Remove(_id)) {
                service.SetActiveServers(active);
            }

            service.RemoveServer(_id);
        }

        _registered = false;
    }

    /// <inheritdoc />
    public bool CanExecute(View view) {
        lock(_sync) {
            return _visible && _document is { IsValidObject: true } && view is { IsValidObject: true }
                && _document.Equals(view.Document) && _viewId == view.Id.GetIdValue();
        }
    }

    /// <inheritdoc />
    public Outline? GetBoundingBox(View view) {
        lock(_sync) {
            return _visible && (view == null || CanExecute(view)) ? _scene?.GetBounds() : null;
        }
    }

    /// <inheritdoc />
    public void RenderScene(View view, DisplayStyle displayStyle) {
        try {
            lock(_sync) {
                if(!CanExecute(view) || DrawContext.IsInterrupted()) {
                    return;
                }

                _scene?.Render(CameraChanged);
                _failed = false;
            }
        } catch(Exception error) {
            // Исключение из потока отрисовки нельзя передавать в Revit или показывать напрямую в WPF.
            if(!Failed) {
                Trace.TraceError(error.ToString());
            }

            _failed = true;
        }
    }

    /// <inheritdoc />
    public bool UseInTransparentPass(View view) {
        return false;
    }

    /// <inheritdoc />
    public bool UsesHandles() {
        return false;
    }

    /// <inheritdoc />
    public Guid GetServerId() {
        return _id;
    }

    /// <inheritdoc />
    public ExternalServiceId GetServiceId() {
        return ExternalServices.BuiltInExternalServices.DirectContext3DService;
    }

    /// <inheritdoc />
    public string GetName() {
        return nameof(RevitSpatialDiagnostics);
    }

    /// <inheritdoc />
    public string GetDescription() {
        return "RevitSpatialDiagnostics";
    }

    /// <inheritdoc />
    public string GetVendorId() {
        return "BIM4Everyone";
    }

    /// <inheritdoc />
    public string GetApplicationId() {
        return nameof(RevitSpatialDiagnostics);
    }

    /// <inheritdoc />
    public string GetSourceId() {
        return _id.ToString();
    }

    // Сохраняет порядок уже активных серверов приложения.
    private void Register() {
        var service = GetService();
        service.AddServer(this);
        _registered = true;
        try {
            var active = service
                .GetActiveServerIds()
                .ToList();
            active.Add(_id);
            service.SetActiveServers(active);
        } catch {
            Unregister();
            throw;
        }
    }

    // Служба общая для приложения. Ею могут одновременно пользоваться сторонние плагины.
    private MultiServerService GetService() {
        return (MultiServerService) ExternalServiceRegistry.GetService(GetServiceId());
    }

    // Секущая плоскость задаёт стабильную отметку габаритов независимо от положения камеры.
    private static double GetCutElevation(ViewPlan plan) {
        using var range = plan.GetViewRange();
        var id = range.GetLevelId(PlanViewPlane.CutPlane);
        var level = plan.Document.GetElement(id) as Level ?? plan.GenLevel;
        return level.ProjectElevation + range.GetOffset(PlanViewPlane.CutPlane);
    }
}

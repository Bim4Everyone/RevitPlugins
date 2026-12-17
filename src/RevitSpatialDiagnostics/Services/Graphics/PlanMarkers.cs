using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

using Autodesk.Revit.DB;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.Services.Graphics;

/// <summary>Временные номера на одном плане. Владеет только индексами, созданными этим окном.</summary>
internal sealed class PlanMarkers : IDisposable {
    private readonly Dictionary<int, InCanvasControlData> _controls = [];
    private readonly Stopwatch _check = new();
    private TemporaryGraphicsManager? _manager;
    private PlanGeometry? _geometry;
    private ElementId? _viewId;

    public MarkerImages Images { get; } = new();

    /// <summary>Обновляет метки при смене кадра и восстанавливает потерянные контролы.</summary>
    public bool Show(ViewPlan plan, PlanGeometry? geometry) {
        if(geometry == null || geometry.Markers.Count == 0) {
            return Clear();
        }

        if(_geometry == geometry && _viewId == plan.Id && AreControlsPresent()) {
            return false;
        }

        if(_manager is { IsValidObject: false }) {
            Release();
        }

        Clear();
        _manager ??= TemporaryGraphicsManager.GetTemporaryGraphicsManager(plan.Document);
        try {
            double z = plan.GenLevel.ProjectElevation;
            foreach(var marker in geometry.Markers) {
                var point = new XYZ(marker.Center.X, marker.Center.Y, z);
                Add(marker, point, plan.Id);
            }

            _viewId = plan.Id;
            _geometry = geometry;
            _check.Restart();
            return true;
        } catch {
            Clear();
            throw;
        }
    }

    /// <summary>Снимает собственные метки с плана, не очищая общую временную графику документа.</summary>
    public bool Clear() {
        _geometry = null;
        _viewId = null;
        if(_controls.Count == 0 || _manager == null) {
            return false;
        }

        if(!_manager.IsValidObject) {
            Release();
            return true;
        }

        var active = new HashSet<int>(_manager.GetAll());
        foreach(int index in _controls.Keys.ToArray()) {
            if(active.Contains(index)) {
                _manager.RemoveControl(index);
            }

            _controls[index].Dispose();
            _controls.Remove(index);
        }

        return true;
    }

    /// <inheritdoc />
    public void Dispose() {
        Release();
        Images.Dispose();
    }

    // Revit может сбросить временную графику без смены активной строки или геометрии.
    private bool AreControlsPresent() {
        if(_manager is not { IsValidObject: true }) {
            return false;
        }

        if(_check.ElapsedMilliseconds < 500) {
            return true;
        }

        _check.Restart();
        var active = new HashSet<int>(_manager.GetAll());
        return _controls.Keys.All(active.Contains);
    }

    // Оставляет файлы доступными до конца сеанса, даже если пришлось получить менеджер заново.
    private void Release() {
        foreach(var data in _controls.Values) {
            data.Dispose();
        }

        _controls.Clear();
        _manager?.Dispose();
        _manager = null;
        _geometry = null;
        _viewId = null;
    }

    // Revit может повторно читать данные BMP до удаления соответствующего контрола.
    private void Add(PlanMarker marker, XYZ point, ElementId viewId) {
        var data = new InCanvasControlData(Images.GetPath(marker), point);
        int index;
        try {
            index = _manager!.AddControl(data, viewId);
        } catch {
            data.Dispose();
            throw;
        }

        _controls.Add(index, data);
        _manager.SetVisibility(index, true);
    }
}

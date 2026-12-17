using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

using dosymep.Revit;
using dosymep.SimpleServices;

using RevitSpatialDiagnostics.Models;

using Point = System.Windows.Point;

namespace RevitSpatialDiagnostics.Services;

/// <summary>Готовит снимок помещений по исходным границам отделки, сохраняя дефекты каждого стыка.</summary>
internal sealed class RoomDiagnosticsSource(RevitRepository repository, ILocalizationService localization)
    : IDiagnosticsSource {
    private const int RefreshMilliseconds = 35;
    private readonly RevitRepository _repository = repository;
    private readonly ILocalizationService _localization = localization;

    private readonly Dictionary<string, SpatialItem> _rooms = [];
    private readonly HashSet<string> _selection = [];
    private RoomRefreshQueue _queue = new(repository);

    public bool HasPending => _queue.First != null;

    /// <inheritdoc />
    public DiagnosticsSnapshot Read() {
        var selection = _repository.GetSelection();
        if(_rooms.Count > 0) {
            _rooms.Clear();
            _queue = new RoomRefreshQueue(_repository);
        }

        _selection.Clear();
        using var options = CreateOptions();
        foreach(var room in _repository.GetRooms()) {
            if(selection.Contains(room.Id)) {
                _selection.Add(room.UniqueId);
            }

            _rooms.Add(room.UniqueId, ReadRoom(room, options, null));
        }

        return Snapshot();
    }

    /// <inheritdoc />
    public DiagnosticsSnapshot? Refresh(string? activeId, IReadOnlyCollection<ElementId> changes, bool verify) {
        if(changes.Count == 0 && !verify && !HasPending) {
            return null;
        }

        _queue.Schedule(changes, _rooms.Keys);
        bool priority = activeId != null && (verify || _queue.Contains(activeId));
        if(!priority && !HasPending) {
            return null;
        }

        var timer = Stopwatch.StartNew();
        using var options = CreateOptions();
        bool changed = priority && UpdateRoom(activeId!, options);
        while(_queue.First is string key && timer.ElapsedMilliseconds < RefreshMilliseconds) {
            changed |= UpdateRoom(key, options);
        }

        return changed ? Snapshot() : null;
    }

    // Оставляет ссылку неизменной, если модель, список и графика уже совпадают.
    private bool UpdateRoom(string id, SpatialElementBoundaryOptions options) {
        _rooms.TryGetValue(id, out var previous);
        if(_repository.Document.GetElement(id) is not Room room) {
            _queue.Forget(id, previous);
            return _rooms.Remove(id);
        }

        var next = ReadRoom(room, options, previous);
        if(previous != null) {
            if(RoomResults.Same(previous, next)) {
                return false;
            }

            RoomResults.KeepNumbers(previous, next);
        }

        _rooms[id] = next;
        return true;
    }

    // Всегда использует выбор на момент открытия, даже если в модели уже выделен разделитель.
    private SpatialItem ReadRoom(Room room, SpatialElementBoundaryOptions options, SpatialItem? previous) {
        var item = _repository.ReadItem(room, _selection.Contains(room.UniqueId));
        var footprint = _repository.GetFootprint(room);
        ReadBoundary(room, options, item, footprint);
        footprint.Bounds ??= RoomBounds.FromBoundary(item.Boundary);
        _queue.Record(footprint, previous, item);
        return item;
    }

    // Поддерживает один и тот же способ получения границ при запуске и обновлениях.
    private static SpatialElementBoundaryOptions CreateOptions() {
        return new SpatialElementBoundaryOptions {
            SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish
        };
    }

    // Передаёт окну единый набор актуальных строк без повторного чтения выделения.
    private DiagnosticsSnapshot Snapshot() {
        var ordered = _rooms.Values
            .OrderBy(item => item.Number)
            .ThenBy(item => item.Id)
            .ToList();
        return new DiagnosticsSnapshot(ordered);
    }

    // Не выдаёт недоступную геометрию за успешно проверенное помещение.
    private void ReadBoundary(
        Room room,
        SpatialElementBoundaryOptions options,
        SpatialItem item,
        RoomFootprint footprint) {
        var analysis = new ContourAnalysis();
        var parts = new List<BoundaryPart>();
        bool complete = true;
        try {
            var loops = room.GetBoundarySegments(options);
            if(loops == null || loops.Count == 0) {
                return;
            }

            for(int i = 0; i < loops.Count; i++) {
                var loop = ReadLoop(loops[i], i, footprint);
                complete &= loop.Length != 0 && loop.All(part => part?.CanIntersect == true);
                parts.AddRange(loop.OfType<BoundaryPart>());
                analysis.AddLoop(loop);
            }
        } catch(Exception error) when(error is Autodesk.Revit.Exceptions.ApplicationException
                                      or InvalidOperationException or ArgumentException) {
            complete = false;
        }

        item.Boundary = parts;
        if(!complete) {
            string key = parts.Count == 0 ? "MainWindow.ReadError" : "MainWindow.Partial";
            item.Notice = _localization.GetLocalizedString(key);
        }

        if(complete || analysis.Findings.Count > 0) {
            item.Issues = analysis.Findings
                .Select(CreateIssue)
                .ToList();
        }
    }

    // Пустая позиция запрещает сравнение сегментов через отсутствующую границу.
    private BoundaryPart?[] ReadLoop(IList<BoundarySegment> segments, int loopIndex, RoomFootprint footprint) {
        var parts = new BoundaryPart?[segments.Count];
        for(int i = 0; i < segments.Count; i++) {
            using var segment = segments[i];
            try {
                long hostId = RecordSource(segment.ElementId, footprint);
                using var curve = segment.GetCurve();
                if(curve == null || !curve.IsBound) {
                    continue;
                }

                var part = ReadPart(curve);
                part.Loop = loopIndex;
                part.Index = i;
                var linkId = segment.LinkElementId?.GetIdValue();
                part.SourceId = $"{hostId}/{linkId}";
                if(hostId > 0) {
                    footprint.Boundaries.Add(part.SourceId);
                }

                parts[i] = part;
            } catch(Exception error) when(error is Autodesk.Revit.Exceptions.ApplicationException
                                          or InvalidOperationException or ArgumentException) {
                parts[i] = null;
            }
        }

        return parts;
    }

    // Сохраняет ID даже для нечитаемой кривой. Неудача чтения типа не мешает анализу сегмента.
    private long RecordSource(ElementId? host, RoomFootprint footprint) {
        long id = host?.GetIdValue() ?? -1;
        if(host == null || id <= 0 || !footprint.Sources.Add(id)) {
            return id;
        }

        try {
            var source = _repository.Document.GetElement(host);
            var type = source?.GetTypeId();
            if(type.IsNotNull()) {
                footprint.Types.Add(type.GetIdValue());
            }
        } catch(Exception error) when(error is Autodesk.Revit.Exceptions.ApplicationException
                                      or InvalidOperationException or ArgumentException) {
            Trace.TraceWarning(error.Message);
        }

        return id;
    }

    // Нормаль определяет направление дуги. У сплайна проверяются стыки, но не пересечения хорд.
    private static BoundaryPart ReadPart(Curve curve) {
        var start = ToPoint(curve.GetEndPoint(0));
        var end = ToPoint(curve.GetEndPoint(1));
        if(curve is Line) {
            return new BoundaryPart(start, end);
        }

        if(curve is Arc arc && Math.Abs(arc.Normal.Z) > 1 - 1e-12) {
            double sweep = Math.Sign(arc.Normal.Z) * arc.Length / arc.Radius;
            return new BoundaryPart(start, end, ToPoint(arc.Center), sweep);
        }

        return new BoundaryPart(start, end) {
            Sketch = curve
                .Tessellate()
                .Select(ToPoint)
                .ToArray()
        };
    }

    // Границы помещения в плоскости уровня анализируются в исходных координатах XY.
    private static Point ToPoint(XYZ point) {
        return new Point(point.X, point.Y);
    }

    // Форматирование не участвует в принятии решения о наличии зазора.
    private ContourIssue CreateIssue(ContourFinding finding, int index) {
        string action = finding.Kind switch {
            ContourIssueKind.Gap => "Issue.CheckJoint",
            ContourIssueKind.Crossing => "Issue.CheckCrossing",
            ContourIssueKind.Overlap => "Issue.CheckDuplicate",
            _ => throw new ArgumentOutOfRangeException(nameof(finding))
        };
        string value = "—";
        if(finding.Kind != ContourIssueKind.Crossing) {
            double mm = UnitUtils.ConvertFromInternalUnits(finding.Target.Length, UnitTypeId.Millimeters);
            string format = mm < 0.001 ? "G6" : "0.######";
            string unit = _localization.GetLocalizedString("Issue.Unit");
            value = $"{mm.ToString(format, CultureInfo.CurrentCulture)} {unit}";
        }

        string type = _localization.GetLocalizedString($"Issue.{finding.Kind}");
        string recommendation = _localization.GetLocalizedString(action);
        return new ContourIssue(index + 1, type, value, recommendation) { Finding = finding };
    }
}

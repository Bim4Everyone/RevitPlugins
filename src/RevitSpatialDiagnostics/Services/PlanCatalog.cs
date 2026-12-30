using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

using dosymep.Revit;
using dosymep.SimpleServices;

using RevitSpatialDiagnostics.Models;
using RevitSpatialDiagnostics.Services.Visibility;

using Point = System.Windows.Point;

namespace RevitSpatialDiagnostics.Services;

/// <summary>Сначала проверяет настройки планов, затем собирает недостающие данные в окне подбора.</summary>
internal sealed class PlanCatalog(
    RevitRepository repository,
    IRoomVisibilityInspector inspector,
    ILocalizationService localization) {
    private const int BatchMilliseconds = 25;
    private readonly RevitRepository _repository = repository;
    private readonly IRoomVisibilityInspector _inspector = inspector;
    private readonly ILocalizationService _localization = localization;
    private readonly PlanCache _cache = new();
    private readonly List<CachedPlan> _views = [];
    private readonly List<PlanChoice> _plans = [];
    private readonly List<int> _quick = [];
    private readonly List<int> _exact = [];
    private HashSet<ElementId> _open = [];
    private ElementId? _active;
    private ElementId _phase = ElementId.InvalidElementId;
    private SpatialItem? _item;
    private ContourIssue? _issue;
    private bool _isolated;
    private bool _reveal;
    private bool _temporary;
    private bool _dirty;
    private string? _priority;
    private IReadOnlyList<string> _visible = [];

    public bool HasPending { get; private set; }
    public bool IsIncomplete => _quick.Count > 0 || _exact.Count > 0;
    public IReadOnlyList<PlanChoice> Plans => _plans;
    public PlanChoice? Suggested => PlanChoice.Suggest(_plans);
    public PlanCrop? ActiveCrop { get; private set; }

    /// <summary>Снимает текущий выбор, оставляя проверенные планы доступными при возврате к помещению.</summary>
    public void Reset() {
        _item = null;
        _views.Clear();
        _plans.Clear();
        _quick.Clear();
        _exact.Clear();
        ActiveCrop = null;
        HasPending = false;
    }

    /// <summary>Удаляет только результаты, зависящие от правок. Переход на другую вкладку сюда не попадает.</summary>
    public void ModelChanged(IReadOnlyCollection<ElementId> changes) {
        var ids = _cache.ApplyChanges(_repository.Document, changes);
        if(ids == null) {
            _inspector.Invalidate(null);
        } else {
            foreach(var id in ids) {
                _inspector.Invalidate(id);
            }
        }

        _dirty = true;
    }

    /// <summary>Получает фактические строки таблицы после фильтрации и остановки прокрутки.</summary>
    public void Prioritize(PlanChoice? selected, IReadOnlyList<string> visible) {
        _priority = selected?.UniqueId;
        _visible = visible;
    }

    /// <summary>Вне окна выбора дорогой запрос разрешён только для открытых вкладок.</summary>
    public bool Update(Room room, SpatialItem item, ContourIssue? issue, PlanCheckMode mode) {
        bool changed = SynchronizePlans(room, item, issue);
        if(mode == PlanCheckMode.Paused || !IsIncomplete) {
            HasPending = false;
            return changed;
        }

        // При быстрой смене помещений сначала даём Revit обработать следующий выбор.
        bool prepare = mode != PlanCheckMode.Preload || !changed;
        var timer = Stopwatch.StartNew();
        while(IsIncomplete) {
            int index = NextIndex(mode, prepare);
            if(index < 0) {
                break;
            }

            var plan = _plans[index];
            bool exact = plan.IsOpen || plan.IsCurrent || _exact.Contains(index);
            if(exact && !plan.IsCurrent && !plan.IsOpen && changed) {
                // Возвращаем управление WPF перед первой дорогой выборкой неактивного вида.
                break;
            }

            _quick.Remove(index);
            _exact.Remove(index);
            Process(index, room, exact);
            changed = true;
            if(timer.ElapsedMilliseconds >= BatchMilliseconds || exact && !plan.IsOpen) {
                break;
            }
        }

        // Непроверенные строки за пределами экрана не должны поддерживать непрерывный Idling.
        HasPending = IsIncomplete && NextIndex(mode, true) >= 0;
        return changed;
    }

    /// <summary>Проверяет только запрошенный вид перед переходом. Очередь остальных строк сохраняется.</summary>
    public PlanChoice Check(ViewPlan plan, Room room, SpatialItem item, ContourIssue? issue) {
        var entry = _cache.Get(plan);
        var row = CreateRow(entry);
        row.IsCurrent = _repository.ActiveUiDocument.ActiveView?.Id == plan.Id;
        row.IsOpen |= row.IsCurrent;
        _phase = RevitRepository.GetPhase(room);
        entry.Prepared = false;
        Evaluate(room, plan, entry, item);
        Inspect(room, plan, entry, true);
        Fill(row, entry, entry.Rooms[room.Id], issue);
        UpdateCheckedRow(entry, room.Id);
        return row;
    }

    // При отказе Revit сохраняет позиции всех остальных строк, поиск и уже известные результаты.
    private void UpdateCheckedRow(CachedPlan entry, ElementId roomId) {
        int index = _views.IndexOf(entry);
        if(index < 0 || _item != entry.Rooms[roomId].Item) {
            return;
        }

        var current = CreateRow(entry);
        if(current.IsCurrent) {
            ActiveCrop = null;
        }

        Fill(current, entry, entry.Rooms[roomId], _issue);
        _plans[index] = current;
        _quick.Remove(index);
        _exact.Remove(index);
    }

    // Перестраивает представление из снимков, если изменились вкладки, цель лупы или исходные данные.
    private bool SynchronizePlans(Room room, SpatialItem item, ContourIssue? issue) {
        var active = _repository.ActiveUiDocument.ActiveView;
        var open = _repository.GetOpenViewIds();
        CheckModes(active as ViewPlan);
        if(!_dirty && _item == item && _issue == issue && _active == active?.Id && _open.SetEquals(open)) {
            return false;
        }

        _active = active?.Id;
        _open = open;
        _issue = issue;
        _item = item;
        _phase = RevitRepository.GetPhase(room);
        Rebuild(room);
        _dirty = false;
        return true;
    }

    // Временное скрытие может поменяться без обычного уведомления о редактировании документа.
    private void CheckModes(ViewPlan? view) {
        bool isolate = view?.IsTemporaryHideIsolateActive() == true;
        bool reveal = view?.IsInTemporaryViewMode(TemporaryViewMode.RevealHiddenElements) == true;
        bool temporary = view?.IsTemporaryViewPropertiesModeEnabled() == true;
        if(_active == view?.Id && _isolated == isolate && _reveal == reveal && _temporary == temporary) {
            return;
        }

        if(_active != null && (_isolated || _reveal || _temporary)) {
            DropTemporary(_active);
        }

        if(view != null && (isolate || reveal || temporary)) {
            DropTemporary(view.Id);
        }

        _isolated = isolate;
        _reveal = reveal;
        _temporary = temporary;
    }

    // Состояния временных режимов не переходят на обычный план.
    private void DropTemporary(ElementId id) {
        _cache.Remove(id);
        _inspector.Invalidate(id);
        _dirty = true;
    }

    // Полный обход API здесь не выполняется. В очереди остаются только неизвестные результаты.
    private void Rebuild(Room room) {
        _plans.Clear();
        _views.Clear();
        _quick.Clear();
        _exact.Clear();
        ActiveCrop = null;
        var views = _cache.ReadLevel(_repository, room)
            .OrderByDescending(entry => entry.Id == _active)
            .ThenByDescending(entry => _open.Contains(entry.Id))
            .ThenBy(entry => entry.Name);
        var roomId = room.Id;
        foreach(var entry in views) {
            var row = CreateRow(entry);
            if(entry.Rooms.TryGetValue(roomId, out var saved) && saved.Item == _item) {
                Fill(row, entry, saved, _issue);
                if(row.IsLoading) {
                    _exact.Add(_plans.Count);
                }
            } else {
                _quick.Add(_plans.Count);
            }

            _views.Add(entry);
            _plans.Add(row);
        }
    }

    // Проверка открытых вкладок нужна для обеих луп. Быстрый проход доступен всему этажу.
    private int NextIndex(PlanCheckMode mode, bool prepare) {
        int open = _plans.FindIndex(row => row.IsLoading && (row.IsCurrent || row.IsOpen));
        if(open >= 0 || !prepare) {
            return open;
        }

        if(_quick.Count > 0) {
            return _quick[0];
        }

        if(mode is not (PlanCheckMode.Browse or PlanCheckMode.CheckAll) || _exact.Count == 0) {
            return -1;
        }

        if(_priority != null && (mode == PlanCheckMode.CheckAll || _visible.Contains(_priority))) {
            int selected = _exact.FindIndex(i => _plans[i].UniqueId == _priority);
            if(selected >= 0) {
                return _exact[selected];
            }
        }

        foreach(string id in _visible) {
            int index = _exact.FindIndex(i => _plans[i].UniqueId == id);
            if(index >= 0) {
                return _exact[index];
            }
        }

        return mode == PlanCheckMode.CheckAll ? _exact[0] : -1;
    }

    // Ошибка чтения одного плана не прерывает обработку остальных.
    private void Process(int index, Room room, bool exact) {
        var entry = _views[index];
        var row = CreateRow(entry);
        _plans[index] = row;
        try {
            if(_repository.Document.GetElement(entry.Id) is not ViewPlan plan || plan.UniqueId != entry.UniqueId) {
                row.IsLoading = false;
                row.Reason = _localization.GetLocalizedString("PlanNav.Changed");
                return;
            }

            Evaluate(room, plan, entry, _item!);
            Inspect(room, plan, entry, exact);
            Fill(row, entry, entry.Rooms[room.Id], _issue);
            if(row.IsLoading) {
                _exact.Add(index);
            }
        } catch(Exception error) when(error is Autodesk.Revit.Exceptions.ApplicationException
                                      or InvalidOperationException or ArgumentException) {
            Trace.TraceError(error.ToString());
            row.IsLoading = false;
            row.Reason = _localization.GetLocalizedString("PlanNav.Check");
        }
    }

    // Положение комнаты и всего контура не зависит от того, какую проблему выбрали в таблице.
    private static void Evaluate(Room room, ViewPlan plan, CachedPlan entry, SpatialItem item) {
        bool refresh = !entry.Prepared;
        if(refresh) {
            entry.Crop = GetCrop(plan);
            entry.Phase = plan.GetParamValueOrDefault(BuiltInParameter.VIEW_PHASE, ElementId.InvalidElementId);
            entry.Prepared = true;
        }

        var id = room.Id;
        if(refresh || !entry.Rooms.TryGetValue(id, out var saved) || saved.Item != item) {
            var crop = entry.Crop;
            bool? inside = crop?.IncludesRoom(GetLocation(room), item);
            bool fits = crop != null && item.Boundary.Count > 0 && item.Boundary.All(p => crop.ContainsPath(p.Draw()));
            entry.Rooms[id] = new RoomPlanResult(item, inside, fits);
        }
    }

    // Точная выборка выполняется только по явной команде либо в очереди открытого подбора.
    private void Inspect(Room room, ViewPlan plan, CachedPlan entry, bool exact) {
        var saved = entry.Rooms[room.Id];
        saved.Visibility = exact
            ? _inspector.Inspect(room, plan, saved.Inside)
            : _inspector.TryInspectFast(room, plan, saved.Inside);
    }

    // При переключении лупы заново проверяется только попадание выбранной цели в обрезку.
    private void Fill(PlanChoice row, CachedPlan entry, RoomPlanResult saved, ContourIssue? issue) {
        var crop = entry.Crop;
        row.IsPrechecked = true;
        row.IsSamePhase = _phase == ElementId.InvalidElementId
            || entry.Phase == ElementId.InvalidElementId || _phase == entry.Phase;
        row.HasContour = saved.Item.Boundary.Count > 0;
        row.CanShowContour = saved.Fits;
        row.CropKnown = crop != null;
        var target = issue?.Finding?.Target;
        row.CanShowIssue = target != null && crop != null && crop.ContainsPath(target.Draw());
        if(saved.Visibility == null) {
            return;
        }

        row.IsLoading = false;
        row.Visibility = saved.Visibility.State;
        row.Reason = saved.Visibility.Reason;
        if(crop == null) {
            row.Reason += " " + _localization.GetLocalizedString("PlanNav.Crop");
        }

        if(row.IsCurrent && row.IsSamePhase && row.Visibility == VisibilityState.Visible) {
            ActiveCrop = crop;
        }
    }

    // Состояния открытой вкладки и активного вида различаются даже при одном помещении.
    private PlanChoice CreateRow(CachedPlan plan) {
        return new PlanChoice(plan.UniqueId, plan.Name) {
            IsCurrent = plan.Id == _active,
            IsOpen = _open.Contains(plan.Id),
            IsLoading = true,
            IsSamePhase = true
        };
    }

    // Неизвестная обрезка исключает автоматический зум, остальные причины всё равно проверяются.
    private static PlanCrop? GetCrop(ViewPlan plan) {
        try {
            return RevitRepository.ReadCrop(plan);
        } catch(Exception error) when(error is Autodesk.Revit.Exceptions.ApplicationException
                                      or InvalidOperationException or ArgumentException) {
            Trace.TraceWarning(error.Message);
            return null;
        }
    }

    // Не подменяет точку размещения помещения координатой марки или серединой габаритов.
    private static Point? GetLocation(Room room) {
        if(room.Location is not LocationPoint location) {
            return null;
        }

        var point = location.Point;
        return new Point(point.X, point.Y);
    }
}

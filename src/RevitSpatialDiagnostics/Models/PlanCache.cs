using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace RevitSpatialDiagnostics.Models;

/// <summary>Разделяет настройки вида и результаты отдельных помещений одного документа.</summary>
internal sealed class PlanCache {
    private readonly Dictionary<ElementId, CachedPlan> _plans = [];
    private readonly HashSet<ElementId> _levels = [];

    /// <summary>Список этажа запрашивается один раз до изменения состава видов.</summary>
    public IEnumerable<CachedPlan> ReadLevel(RevitRepository repository, Room room) {
        var level = room.LevelId;
        if(!_levels.Contains(level)) {
            foreach(var view in repository.GetFloorPlans(room, null)) {
                Get(view);
            }

            _levels.Add(level);
        }

        return _plans.Values.Where(plan => plan.Level == level);
    }

    /// <summary>Получает запись активного или выбранного вида и при первом обращении запоминает связи.</summary>
    public CachedPlan Get(ViewPlan view) {
        var id = view.Id;
        if(_plans.TryGetValue(id, out var saved) && saved.UniqueId == view.UniqueId) {
            return saved;
        }

        var plan = new CachedPlan(id, view.UniqueId, view.Name, view.GenLevel.Id) {
            Template = view.ViewTemplateId,
            Primary = view.GetPrimaryViewId()
        };
        _plans[id] = plan;
        return plan;
    }

    /// <summary>Сбрасывает настройки плана и результаты его помещений при изменении временного режима.</summary>
    public void Remove(ElementId id) {
        if(_plans.TryGetValue(id, out var saved)) {
            _levels.Remove(saved.Level);
            _plans.Remove(id);
        }
    }

    /// <summary>Возвращает затронутые выборки видов либо null при глобальном изменении документа.</summary>
    public HashSet<ElementId>? ApplyChanges(Document document, IReadOnlyCollection<ElementId> changes) {
        var views = new HashSet<ElementId>();
        var rooms = new HashSet<ElementId>();
        var levels = new HashSet<ElementId>();
        foreach(var id in changes) {
            var element = document.GetElement(id);
            if(element is View || _plans.ContainsKey(id)) {
                views.Add(id);
            } else if(element is Room room) {
                rooms.Add(id);
                levels.Add(room.LevelId);
            } else if(IsGlobal(element)) {
                _levels.Clear();
                _plans.Clear();
                return null;
            }
        }

        var affected = DropViews(views);
        if(rooms.Count > 0) {
            DropRooms(rooms, levels, affected);
        }

        return affected;
    }

    // Неизвестное удаление и общие правила могут изменить выборку на произвольном этаже.
    private static bool IsGlobal(Element? element) {
        return element is null or FilterElement or Level or Phase or PhaseFilter or AreaVolumeSettings
            or RevitLinkType or DesignOption or ProjectInfo;
    }

    // Учитывает изменённый шаблон и основной вид зависимого плана.
    private HashSet<ElementId> DropViews(HashSet<ElementId> views) {
        if(views.Count == 0) {
            return [];
        }

        _levels.Clear();
        var affected = _plans.Values
            .Where(plan => views.Contains(plan.Id) || views.Contains(plan.Template) || views.Contains(plan.Primary))
            .Select(plan => plan.Id);
        var ids = new HashSet<ElementId>(affected);
        foreach(var id in ids) {
            _plans.Remove(id);
        }

        return ids;
    }

    // Сохраняет ответы для остальных помещений. При переносе затронуты и старый, и новый этаж.
    private void DropRooms(HashSet<ElementId> rooms, HashSet<ElementId> levels, HashSet<ElementId> affected) {
        foreach(var plan in _plans.Values) {
            if(levels.Contains(plan.Level) || rooms.Any(plan.Rooms.ContainsKey)) {
                affected.Add(plan.Id);
                foreach(var room in rooms) {
                    plan.Rooms.Remove(room);
                }
            }
        }
    }
}

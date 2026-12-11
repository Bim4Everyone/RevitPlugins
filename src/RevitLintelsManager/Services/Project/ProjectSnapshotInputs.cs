using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Revit;

using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Geometry;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Services.Project;

/// <summary>Связывает изменения документа с экземплярами и конструкциями последнего чтения.</summary>
internal sealed class ProjectSnapshotInputs {
    private readonly HashSet<ElementId> _changedStructures = [];
    private readonly Dictionary<ElementId, HashSet<ElementId>> _dependencies = [];
    private readonly Dictionary<ElementId, HashSet<ElementId>> _dependents = [];
    private readonly HashSet<ElementId> _dirty = [];
    private readonly HashSet<ElementId> _eventStructures = [];
    private readonly HashSet<string> _families;
    private readonly HashSet<ElementId> _instances = [];
    private readonly HashSet<ElementId> _lintelDefinition = [];
    private readonly HashSet<ElementId> _nestedLintelOwners = [];
    private readonly Dictionary<ElementId, GeometryBounds> _openingBounds = [];
    private readonly HashSet<string> _parameters;
    private readonly double _ruleReach;
    private readonly double _searchMargin;
    private readonly HashSet<ElementId> _shared = [];
    private readonly Dictionary<ElementId, GeometryBounds> _structures = [];
    private readonly HashSet<string> _structureTypes;
    private double _margin;
    private MatchColumns<KeyValuePair<ElementId, GeometryBounds>> _openingIndex;
    private double _openingSpan;
    private ElementId[] _unlocatedOpenings;

    internal ProjectSnapshotInputs(Document document, ManagerConfigSnapshot config) {
        _families = config.OpeningFamilies
            .Select(f => f.UniqueId)
            .Append(config.LintelFamily.UniqueId)
            .ToHashSet();
        _structureTypes = config.ReinforcedConcreteTypes
            .Concat(config.SteelTypes)
            .Select(t => t.UniqueId)
            .ToHashSet();
        _structureTypes.Remove(null);
        _parameters = config.ParameterNames.Values
            .Append(config.OpeningWidthParameterName)
            .ToHashSet();
        _ruleReach = config.Rules
            .SelectMany(group => group.Rules)
            .Select(rule => rule.WallSupport)
            .DefaultIfEmpty()
            .Max();
        _searchMargin = RevitGeometry.ToInternalLength(config.MatchLimits.SearchMm) * Math.Sqrt(3)
                        + RevitGeometry._lengthEpsilon;
        foreach(string key in config.LintelTypes
                    .Select(type => type.UniqueId)
                    .Append(config.LintelFamily.UniqueId)
                    .Where(id => id is not null)) {
            if(document.GetElement(key) is { } element) {
                _lintelDefinition.Add(element.Id);
            }
        }

        using var parameters = new FilteredElementCollector(document).OfClass(typeof(ParameterElement));
        using var links = new FilteredElementCollector(document).OfClass(typeof(RevitLinkInstance));
        _shared.UnionWith(
            parameters
                .Where(p => _parameters.Contains(p.Name))
                .Select(p => p.Id));
        foreach(var link in links) {
            _shared.Add(link.Id);
            _shared.Add(link.GetTypeId());
        }

        _shared.UnionWith(
            document.Phases
                .Cast<Phase>()
                .Select(phase => phase.Id));
    }

    public bool FullRead { get; private set; }
    public bool LocksChanged { get; private set; }
    public bool StructuresChanged => _changedStructures.Count > 0;
    public IReadOnlyCollection<ElementId> ChangedStructures => _changedStructures;
    public IReadOnlyCollection<ElementId> Dirty => _dirty;

    /// <summary>Начинает новый каталог при первом или полном чтении документа.</summary>
    internal void ResetCatalog() {
        _instances.Clear();
        _nestedLintelOwners.Clear();
        _dependencies.Clear();
        _dependents.Clear();
        _openingBounds.Clear();
        _openingIndex = null;
        _structures.Clear();
        _eventStructures.Clear();
        _changedStructures.Clear();
        _dirty.Clear();
    }

    /// <summary>Сохраняет ID для исправления или удаления ранее нечитаемого экземпляра.</summary>
    internal void TrackUnreadable(ElementId id) {
        _instances.Add(id);
    }

    /// <summary>Сохраняет зависимости даже для проёма, пока исключённого правилами стены или стадии.</summary>
    internal void TrackInstance(FamilyInstance instance, bool opening, IGeometryReadContext geometry) {
        var id = instance.Id;
        ForgetInstance(id);
        _instances.Add(id);
        AddDependency(id, instance.GetTypeId());
        AddDependency(id, instance.Symbol.Family.Id);
        AddDependency(id, instance.LevelId);
        AddDependency(id, instance.GroupId);
        if(opening) {
            AddDependency(id, instance.Host?.Id);
            _openingBounds[id] = geometry.GetBounds(instance);
            _openingIndex = null;
        }
    }

    /// <summary>Включает всю толщину фактического проёма в поиск строк при изменении соседней конструкции.</summary>
    internal void IncludeCutBounds(ElementId id, GeometryFacts geometry) {
        if(geometry?.TopCenter is not { } center
           || geometry.Wall is not { } wall
           || !_openingBounds.TryGetValue(id, out var bounds)
           || bounds is null) {
            return;
        }

        double width = geometry.Cut?.Width ?? geometry.OpenTop.Value.Width;
        double dx = (Math.Abs(wall.Along.X) * width + Math.Abs(wall.Normal.X) * wall.Thickness) / 2;
        double dy = (Math.Abs(wall.Along.Y) * width + Math.Abs(wall.Normal.Y) * wall.Thickness) / 2;
        _openingBounds[id] = new GeometryBounds(
            new GeometryPoint(
                Math.Min(bounds.Min.X, center.X - dx),
                Math.Min(bounds.Min.Y, center.Y - dy),
                bounds.Min.Z),
            new GeometryPoint(
                Math.Max(bounds.Max.X, center.X + dx),
                Math.Max(bounds.Max.Y, center.Y + dy),
                bounds.Max.Z));
        _openingIndex = null;
    }

    /// <summary>Привязывает стену выреза, тип, группу или вложенный экземпляр к владельцу строки.</summary>
    internal void AddDependency(ElementId instance, ElementId dependency) {
        if(dependency is null
           || dependency == ElementId.InvalidElementId
           || dependency == instance) {
            return;
        }

        if(!_dependents.TryGetValue(dependency, out var owners)) {
            _dependents.Add(dependency, owners = []);
        }

        if(!_dependencies.TryGetValue(instance, out var ids)) {
            _dependencies.Add(instance, ids = []);
        }

        owners.Add(instance);
        ids.Add(dependency);
    }

    /// <summary>Связывает вложенный экземпляр с перемычкой при чтении геометрии и аннотаций.</summary>
    internal void TrackLintelOwner(ElementId lintel, ElementId owner) {
        if(lintel != owner) {
            _nestedLintelOwners.Add(owner);
            AddDependency(lintel, owner);
        }
    }

    /// <summary>Изменение марки или размера затрагивает только строки с одним из его владельцев.</summary>
    internal bool MarkAnnotationOwner(ElementId id) {
        if(_nestedLintelOwners.Contains(id)) {
            return MarkOwner(id);
        }

        if(!_instances.Contains(id)) {
            return false;
        }

        _dirty.Add(id);
        return true;
    }

    /// <summary>Удаляет прежние зависимости перед повторным определением роли экземпляра.</summary>
    internal void ForgetInstance(ElementId id) {
        ForgetDependencies(id);
        _instances.Remove(id);
        if(_openingBounds.Remove(id)) {
            _openingIndex = null;
        }
    }

    // Удаляет прежнего владельца из обратного индекса перед заменой его зависимостей.
    private void ForgetDependencies(ElementId id) {
        if(_dependencies.TryGetValue(id, out var ids)) {
            foreach(var dependency in ids) {
                var owners = _dependents[dependency];
                owners.Remove(id);
                if(owners.Count == 0) {
                    _dependents.Remove(dependency);
                    _nestedLintelOwners.Remove(dependency);
                }
            }

            _dependencies.Remove(id);
        }
    }

    /// <summary>Запоминает старую область влияния конструкции, в том числе для удаления и переноса.</summary>
    internal void TrackStructure(Element element, GeometryBounds bounds, IGeometryReadContext geometry) {
        var id = element.Id;
        ForgetDependencies(id);
        _structures[id] = bounds;
        AddDependency(id, element.LevelId);
        AddDependency(id, element.GroupId);
        foreach(var owner in geometry.GetGeometryOwners(element)
                    .Where(owner => owner is not null)) {
            AddDependency(id, owner.Id);
            AddDependency(id, owner.GetTypeId());
            if(owner is FamilyInstance family) {
                AddDependency(id, family.Symbol?.Family?.Id);
            }
        }
    }

    /// <summary>Учитывает экземпляр и известные зависимости по ID до обращения к удалённому элементу.</summary>
    internal bool MarkOwner(ElementId id) {
        bool known = _instances.Contains(id);
        if(known) {
            _dirty.Add(id);
        }

        if(_dependents.TryGetValue(id, out var owners)) {
            foreach(var owner in owners) {
                if(_structures.ContainsKey(owner)) {
                    _eventStructures.Add(owner);
                } else {
                    _dirty.Add(owner);
                    known = true;
                }
            }
        }

        return known;
    }

    /// <summary>Определяет влияние добавленного, изменённого или удалённого элемента.</summary>
    internal bool Record(Element element, ElementId id) {
        bool relevant = MarkOwner(id) || _lintelDefinition.Contains(id);
        if(_shared.Contains(id)
           || element is Phase or RevitLinkInstance or RevitLinkType
           || (element is ParameterElement
               && _parameters.Contains(element.Name))) {
            _shared.Add(id);
            FullRead = true;
            return true;
        }

        if(element is FamilyInstance instance
           && _families.Contains(instance.Symbol?.Family?.UniqueId)) {
            _dirty.Add(id);
            relevant = true;
        }

        if(element is FamilyInstance { SuperComponent: { } parent }) {
            relevant |= MarkOwner(parent.Id);
            if(_structures.ContainsKey(parent.Id)) {
                _eventStructures.Add(parent.Id);
            }
        }

        if(_structures.ContainsKey(id)
           || IsStructure(element)) {
            _eventStructures.Add(id);
        }

        return relevant;
    }

    // Учитывает стены, плиты, балки и выбранные типы остальных конструкций.
    private bool IsStructure(Element element) {
        if(element is null or ElementType) {
            return false;
        }

        var category = element.Category?.GetBuiltInCategory();
        return element is Wall
               || category is BuiltInCategory.OST_Floors or BuiltInCategory.OST_StructuralFraming
               || (category is BuiltInCategory.OST_StructuralColumns or BuiltInCategory.OST_StructuralFoundation
                   && _structureTypes.Contains(element.Document.GetElement(element.GetTypeId())?.UniqueId));
    }

    /// <summary>Отмечает проёмы у старой и новой позиции конструкции, включая колонну поиска над проёмом.</summary>
    internal bool ResolveStructures(Document document, Func<Document, IGeometryReadContext> openGeometry) {
        if(_eventStructures.Count == 0) {
            return false;
        }

        using var geometry = openGeometry(document);
        bool relevant = false;
        foreach(var id in _eventStructures) {
            if(_structures.TryGetValue(id, out var oldBounds)) {
                relevant |= MarkNearby(oldBounds);
            }

            var element = document.GetElement(id);
            if(IsStructure(element)) {
                relevant |= MarkNearby(geometry.GetOwnerEnvelope(element));
            }
        }

        _changedStructures.UnionWith(_eventStructures);
        _eventStructures.Clear();
        return relevant;
    }

    // Вверх поиск идёт до ближайшей конструкции на любой отметке.
    private bool MarkNearby(GeometryBounds bounds) {
        if(bounds is null) {
            _dirty.UnionWith(_openingBounds.Keys);
            return _openingBounds.Count > 0;
        }

        if(_openingIndex is null) {
            var located = _openingBounds
                .Where(pair => pair.Value is not null)
                .ToList();
            _openingIndex = new MatchColumns<KeyValuePair<ElementId, GeometryBounds>>(located, pair => pair.Value.Min);
            _openingSpan = located
                .Select(pair => Math.Max(
                    pair.Value.Max.X - pair.Value.Min.X,
                    pair.Value.Max.Y - pair.Value.Min.Y))
                .DefaultIfEmpty()
                .Max();
            _unlocatedOpenings = _openingBounds
                .Where(pair => pair.Value is null)
                .Select(pair => pair.Key)
                .ToArray();
        }

        _dirty.UnionWith(_unlocatedOpenings);
        bool relevant = _unlocatedOpenings.Length > 0;
        foreach(var pair in _openingIndex.Within(bounds, _margin + _openingSpan)) {
            var opening = pair.Value;
            if(bounds.Max.X + _margin >= opening.Min.X
               && bounds.Min.X - _margin <= opening.Max.X
               && bounds.Max.Y + _margin >= opening.Min.Y
               && bounds.Min.Y - _margin <= opening.Max.Y) {
                _dirty.Add(pair.Key);
                relevant = true;
            }
        }

        return relevant;
    }

    /// <summary>Закрывает набор изменений только после успешного чтения снимка.</summary>
    internal void Accept(Document document, IReadOnlyList<ManagerLintelSnapshot> lintels) {
        double reach = lintels
            .Select(lintel => (lintel.OpeningWidthMm ?? 0) / 2
                              + Math.Max(lintel.LeftBearingMm ?? 0, lintel.RightBearingMm ?? 0))
            .DefaultIfEmpty()
            .Max();
        _margin = RevitGeometry.ToInternalLength(Math.Max(reach, _ruleReach)) + _searchMargin;
        foreach(var id in _changedStructures
                    .Where(id => document.GetElement(id) is null)) {
            _structures.Remove(id);
            ForgetDependencies(id);
        }

        _changedStructures.Clear();
        _dirty.Clear();
        FullRead = false;
        LocksChanged = false;
    }

    /// <summary>Назначает повторное чтение при изменении общего входа с неизвестными владельцами.</summary>
    internal void InvalidateAll() {
        FullRead = true;
    }

    /// <summary>Назначает проверку замков пар при невозможности определить владельца зависимости.</summary>
    internal void InvalidateLocks() {
        LocksChanged = true;
    }
}

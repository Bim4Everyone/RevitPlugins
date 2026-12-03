using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;

using dosymep.Revit;

using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Models;

/// <summary>Хранит результаты чтения одного документа, пока сессия получает события Revit.</summary>
internal sealed class ProjectReadCache : IDisposable {
    private readonly Document _document;
    private readonly Application _application;
    private readonly Func<Document, IGeometryReadContext> _openGeometry;
    private readonly Dictionary<long, FamilyEntry> _families = [];
    private readonly Dictionary<long, OpeningPlaneEntry> _openingPlanes = [];
    private readonly HashSet<long> _changedIds = [];
    private readonly HashSet<ElementId> _transactionIds = [];
    private AnnotationCatalog _annotations;

    /// <summary>Подписывается на изменения исходного документа и перезагрузку семейств.</summary>
    internal ProjectReadCache(Document document, ManagerConfigSnapshot config, Func<Document, IGeometryReadContext> openGeometry) {
        _document = document;
        _application = document.Application;
        _openGeometry = openGeometry;
        Inputs = new ProjectSnapshotInputs(document, config);
        _application.DocumentChanged += OnDocumentChanged;
        try {
            _application.FamilyLoadedIntoDocument += OnFamilyLoaded;
            _isTracking = true;
        } catch {
            _application.DocumentChanged -= OnDocumentChanged;
            throw;
        }
    }

    internal bool _isTracking { get; private set; }
    internal ProjectSnapshotInputs Inputs { get; }
    internal event Action<DocumentChangedEventArgs, bool> Changed;

    /// <summary>Завершает учёт транзакций после принятия их результата в новом снимке.</summary>
    internal void AcceptSnapshot(IReadOnlyList<ManagerLintelSnapshot> lintels) {
        Inputs.Accept(_document, lintels);
        _transactionIds.Clear();
    }

    private bool _rollingBackPlaneMeasurement;

    // Revit синхронно уведомляет об откате даже без изменённых элементов.
    internal TransactionStatus RollBackPlaneMeasurement(Transaction transaction) {
        _rollingBackPlaneMeasurement = true;
        try {
            return transaction.RollBack();
        } finally {
            _rollingBackPlaneMeasurement = false;
        }
    }

    /// <summary>Опознаёт уведомление об откате собственного измерения плоскостей.</summary>
    internal bool IsPlaneMeasurementRollback(DocumentChangedEventArgs args) =>
        _rollingBackPlaneMeasurement && args.Operation == UndoOperation.TransactionRolledBack
        && _document.Equals(args.GetDocument());

    /// <inheritdoc />
    public void Dispose() {
        if(!_isTracking) {
            return;
        }
        _isTracking = false;
        _application.FamilyLoadedIntoDocument -= OnFamilyLoaded;
        _application.DocumentChanged -= OnDocumentChanged;
        _families.Clear();
        _openingPlanes.Clear();
        _changedIds.Clear();
        _transactionIds.Clear();
        _annotations = null;
    }

    /// <summary>Возвращает измерение именно этого экземпляра после последней правки.</summary>
    internal (string Name, double Offset)? GetOpeningPlane(FamilyInstance instance) {
        return _openingPlanes.TryGetValue(instance.Id.GetIdValue(), out var entry) && entry._key == instance.UniqueId
            ? entry._plane : null;
    }

    /// <summary>Сохраняет числовой результат после отката измерительной транзакции.</summary>
    internal void StoreOpeningPlane(FamilyInstance instance, (string Name, double Offset) plane) {
        _openingPlanes[instance.Id.GetIdValue()] = new OpeningPlaneEntry(instance, plane);
    }

    private sealed class OpeningPlaneEntry(FamilyInstance instance, (string Name, double Offset) plane) {
        internal readonly string _key = instance.UniqueId;
        internal readonly long _familyId = instance.Symbol.Family.Id.GetIdValue();
        internal readonly long _typeId = instance.GetTypeId().GetIdValue();
        internal readonly long? _hostId = instance.Host?.Id.GetIdValue();
        internal readonly long? _hostTypeId = instance.Host?.GetTypeId().GetIdValue();
        internal readonly (string Name, double Offset) _plane = plane;
    }

    /// <summary>Читает геометрию опираний и схему параметров настроенного семейства перемычек.</summary>
    internal LintelDefinitionFacts ReadDefinition(Family family, ManagerConfigSnapshot config,
        Func<LintelDefinitionFacts> read) {
        var entry = GetFamily(family);
        if(entry._config == config && entry._definition is not null) {
            return entry._definition;
        }
        var facts = read();
        entry._definition = facts._complete ? facts : null;
        entry._config = config;
        return facts;
    }

    private sealed class FamilyEntry(Family family) {
        internal readonly string _key = family.UniqueId;
        internal readonly HashSet<long> _types = family.GetFamilySymbolIds()
            .Select(id => (long) id.GetIdValue()).ToHashSet();
        internal ManagerConfigSnapshot _config;
        internal LintelDefinitionFacts _definition;
    }

    // Возвращает данные текущего определения семейства по идентификатору.
    private FamilyEntry GetFamily(Family family) {
        long id = family.Id.GetIdValue();
        if(!_families.TryGetValue(id, out var entry) || entry._key != family.UniqueId) {
            _families[id] = entry = new FamilyEntry(family);
        }
        return entry;
    }

    /// <summary>Перечитывает аннотации, затронутые с предыдущего анализа, и выделяет связи текущего диапазона.</summary>
    internal LintelAnnotationIndex ReadAnnotations(ISet<long> owners) {
        if(owners.Count == 0) {
            return new LintelAnnotationIndex();
        }
        if(_annotations is null) {
            _annotations = new AnnotationCatalog(LintelAnnotationIndex.Collect(_document));
        } else if(_changedIds.Count > 0) {
            ApplyAnnotationChanges();
        }
        _changedIds.Clear();
        return _annotations.ForOwners(owners);
    }

    // Объединяет изменения нескольких транзакций, включая Undo, Redo и откат группы.
    private void OnDocumentChanged(object sender, DocumentChangedEventArgs args) {
        if(!_document.Equals(args.GetDocument()) || IsPlaneMeasurementRollback(args)) {
            return;
        }
        bool relevant;
        try {
            relevant = RecordChanges(args);
        } catch(Exception exception) when(RevitElementRead.IsElementReadException(exception)) {
            _families.Clear();
            _openingPlanes.Clear();
            _annotations = null;
            _changedIds.Clear();
            Inputs.InvalidateAll();
            relevant = true;
        }
        Changed?.Invoke(args, relevant);
    }

    // Собирает локальные изменения, пока исходные элементы доступны в контексте события.
    private bool RecordChanges(DocumentChangedEventArgs args) {
        var ids = args.GetModifiedElementIds().Concat(args.GetDeletedElementIds()).Concat(args.GetAddedElementIds())
            .ToHashSet();
        // Revit может сообщить об откате группы без ID вложенных транзакций.
        if(args.Operation == UndoOperation.TransactionGroupRolledBack) {
            ids.UnionWith(_transactionIds);
        }
        var changed = ids.Select(id => (long) id.GetIdValue()).ToHashSet();
        bool relevant = false;
        foreach(var id in ids) {
            var element = _document.GetElement(id);
            bool affectsRows = Inputs.Record(element, id);
            affectsRows |= RecordAnnotationOwners(element, id);
            if(affectsRows) {
                _transactionIds.Add(id);
                if(_annotations is not null) {
                    _changedIds.Add(id.GetIdValue());
                }
                relevant = true;
            }
        }
        if(Inputs.ResolveStructures(_document, _openGeometry)) {
            _transactionIds.UnionWith(ids);
            relevant = true;
        }
        using var symbols = new ElementClassFilter(typeof(FamilySymbol));
        foreach(var added in args.GetAddedElementIds(symbols)) {
            if(_document.GetElement(added) is FamilySymbol symbol) {
                changed.Add(symbol.Family.Id.GetIdValue());
            }
        }
        foreach(long id in _families.Where(pair => changed.Contains(pair.Key) || pair.Value._types.Overlaps(changed))
            .Select(pair => pair.Key).ToArray()) {
            _families.Remove(id);
            relevant = true;
        }
        if(!relevant) {
            return false;
        }
        foreach(long id in _openingPlanes.Where(pair => changed.Contains(pair.Key)
                || changed.Contains(pair.Value._familyId) || changed.Contains(pair.Value._typeId)
                || (pair.Value._hostId is long host && changed.Contains(host))
                || (pair.Value._hostTypeId is long type && changed.Contains(type)))
            .Select(pair => pair.Key).ToArray()) {
            _openingPlanes.Remove(id);
        }
        return true;
    }

    // Учитывает прежних и новых владельцев переназначенного размера, марки или замка.
    private bool RecordAnnotationOwners(Element element, ElementId id) {
        var previous = _annotations?.GetLinks(id.GetIdValue());
        var current = element is Dimension or IndependentTag || (element is not null and not ElementType
            && element.Category?.GetBuiltInCategory() == BuiltInCategory.OST_Constraints)
            ? new AnnotationLinks(element) : null;
        if(previous is null && current is null) {
            return false;
        }
        if(_annotations is not null) {
            _changedIds.Add(id.GetIdValue());
        }
        if(previous?._unknownLock == true || current?._unknownLock == true) {
            Inputs.InvalidateLocks();
            return true;
        }
        bool relevant = false;
        foreach(long owner in (previous?._owners ?? []).Concat(current?._owners ?? [])) {
            relevant |= Inputs.MarkAnnotationOwner(ToElementId(owner));
        }
        return relevant;
    }

    // Восстанавливает ID владельца с учётом разрядности идентификаторов текущей версии Revit.
    private static ElementId ToElementId(long id) {
#if REVIT_2024_OR_GREATER
        return new ElementId(id);
#else
        return new ElementId(checked((int) id));
#endif
    }

    // При перезагрузке идентификатор семейства может сохраниться или смениться.
    private void OnFamilyLoaded(object sender, FamilyLoadedIntoDocumentEventArgs args) {
        if(args.Status == RevitAPIEventStatus.Succeeded && _document.Equals(args.Document)) {
            bool relevant = false;
            foreach(var id in new[] { args.OriginalFamilyId, args.NewFamilyId }) {
                if(id is not null && id != ElementId.InvalidElementId) {
                    _families.Remove(id.GetIdValue());
                    foreach(long key in _openingPlanes.Where(pair => pair.Value._familyId == id.GetIdValue())
                        .Select(pair => pair.Key).ToArray()) {
                        _openingPlanes.Remove(key);
                    }
                    if(Inputs.Record(_document.GetElement(id), id)) {
                        _transactionIds.Add(id);
                        relevant = true;
                    }
                }
            }
            relevant |= Inputs.ResolveStructures(_document, _openGeometry);
            if(relevant) {
                Changed?.Invoke(null, true);
            }
        }
    }

    // Удалённый ID исчезает из каталога, а у переназначенной ссылки полностью заменяется набор владельцев.
    private void ApplyAnnotationChanges() {
        var affected = _annotations.GetRelatedIds(_changedIds);
        affected.UnionWith(_changedIds);
        foreach(long id in affected) {
            var element = _document.GetElement(ToElementId(id));
            if(element is Dimension or IndependentTag || (element is not null and not ElementType
                && element.Category?.GetBuiltInCategory() == BuiltInCategory.OST_Constraints)) {
                _annotations.Replace(id, new AnnotationLinks(element));
            } else {
                _annotations.Replace(id, null);
            }
        }
    }

    // Обратный индекс позволяет выбирать аннотации владельца без обхода остальных связей документа.
    private sealed class AnnotationCatalog {
        private readonly Dictionary<long, AnnotationLinks> _byId = [];
        private readonly Dictionary<long, HashSet<long>> _byOwner = [];
        private readonly HashSet<long> _unknownLocks = [];

        /// <summary>Индексирует исходные марки и зависимости по владельцам.</summary>
        internal AnnotationCatalog(IEnumerable<AnnotationLinks> annotations) {
            foreach(var item in annotations) {
                Replace(item._id, item);
            }
        }

        /// <summary>Собирает зависимости выбранных владельцев и ограничения с неизвестными ссылками.</summary>
        internal LintelAnnotationIndex ForOwners(ISet<long> owners) =>
            LintelAnnotationIndex.ForOwners(GetRelatedIds(owners).OrderBy(id => id).Select(id => _byId[id]), owners);

        /// <summary>Возвращает владельцев связи до изменения или удаления аннотации.</summary>
        internal AnnotationLinks GetLinks(long id) => _byId.TryGetValue(id, out var links) ? links : null;

        /// <summary>Находит кандидатов на повторное чтение при изменении владельцев.</summary>
        internal HashSet<long> GetRelatedIds(IEnumerable<long> owners) {
            var ids = new HashSet<long>(_unknownLocks);
            foreach(long owner in owners) {
                if(_byOwner.TryGetValue(owner, out var related)) {
                    ids.UnionWith(related);
                }
            }
            return ids;
        }

        /// <summary>Обновляет прямой и обратные индексы одной аннотации после изменения или удаления.</summary>
        internal void Replace(long id, AnnotationLinks current) {
            if(_byId.TryGetValue(id, out var previous)) {
                _byId.Remove(id);
                _unknownLocks.Remove(id);
                foreach(long owner in previous._owners) {
                    var related = _byOwner[owner];
                    related.Remove(id);
                    if(related.Count == 0) {
                        _byOwner.Remove(owner);
                    }
                }
            }
            if(current is null) {
                return;
            }
            _byId.Add(id, current);
            if(current._unknownLock) {
                _unknownLocks.Add(id);
            }
            foreach(long owner in current._owners) {
                if(!_byOwner.TryGetValue(owner, out var related)) {
                    _byOwner.Add(owner, related = []);
                }
                related.Add(id);
            }
        }
    }
}

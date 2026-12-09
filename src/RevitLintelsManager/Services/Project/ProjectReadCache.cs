using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;

using dosymep.Revit;

using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Geometry;
using RevitLintelsManager.Services.Revit;

namespace RevitLintelsManager.Services.Project;

/// <summary>Хранит результаты чтения одного документа, пока сессия получает события Revit.</summary>
internal sealed class ProjectReadCache : IDisposable {
    private readonly Application _application;
    private readonly HashSet<long> _changedIds = [];
    private readonly Document _document;
    private readonly Dictionary<long, FamilyEntry> _families = [];
    private readonly Func<Document, IGeometryReadContext> _openGeometry;
    private readonly Dictionary<long, OpeningPlaneEntry> _openingPlanes = [];
    private readonly HashSet<ElementId> _transactionIds = [];
    private AnnotationCatalog _annotations;

    private bool _rollingBackPlaneMeasurement;

    /// <summary>Подписывается на изменения исходного документа и перезагрузку семейств.</summary>
    internal ProjectReadCache(
        Document document,
        ManagerConfigSnapshot config,
        Func<Document, IGeometryReadContext> openGeometry) {
        _document = document;
        _application = document.Application;
        _openGeometry = openGeometry;
        Inputs = new ProjectSnapshotInputs(document, config);
        _application.DocumentChanged += OnDocumentChanged;
        try {
            _application.FamilyLoadedIntoDocument += OnFamilyLoaded;
            IsTracking = true;
        } catch {
            _application.DocumentChanged -= OnDocumentChanged;
            throw;
        }
    }

    public bool IsTracking { get; private set; }
    public ProjectSnapshotInputs Inputs { get; }

    /// <inheritdoc />
    public void Dispose() {
        if(!IsTracking) {
            return;
        }

        IsTracking = false;
        _application.FamilyLoadedIntoDocument -= OnFamilyLoaded;
        _application.DocumentChanged -= OnDocumentChanged;
        _families.Clear();
        _openingPlanes.Clear();
        _changedIds.Clear();
        _transactionIds.Clear();
        _annotations = null;
    }

    internal event Action<DocumentChangedEventArgs, bool> Changed;

    /// <summary>Завершает учёт транзакций после принятия их результата в новом снимке.</summary>
    internal void AcceptSnapshot(IReadOnlyList<ManagerLintelSnapshot> lintels) {
        Inputs.Accept(_document, lintels);
        _transactionIds.Clear();
    }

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
    internal bool IsPlaneMeasurementRollback(DocumentChangedEventArgs args) {
        return _rollingBackPlaneMeasurement
               && args.Operation == UndoOperation.TransactionRolledBack
               && _document.Equals(args.GetDocument());
    }

    /// <summary>Возвращает измерение именно этого экземпляра после последней правки.</summary>
    internal (string Name, double Offset)? GetOpeningPlane(FamilyInstance instance) {
        return _openingPlanes.TryGetValue(instance.Id.GetIdValue(), out var entry) && entry._key == instance.UniqueId
            ? entry._plane
            : null;
    }

    /// <summary>Сохраняет числовой результат после отката измерительной транзакции.</summary>
    internal void StoreOpeningPlane(FamilyInstance instance, (string Name, double Offset) plane) {
        _openingPlanes[instance.Id.GetIdValue()] = new OpeningPlaneEntry(instance, plane);
    }

    /// <summary>Читает геометрию опираний и схему параметров настроенного семейства перемычек.</summary>
    internal LintelDefinitionFacts ReadDefinition(
        Family family,
        ManagerConfigSnapshot config,
        Func<LintelDefinitionFacts> read) {
        var entry = GetFamily(family);
        if(entry._config == config
           && entry._definition is not null) {
            return entry._definition;
        }

        var facts = read();
        entry._definition = facts.Complete
            ? facts
            : null;
        entry._config = config;
        return facts;
    }

    // Возвращает данные текущего определения семейства по идентификатору.
    private FamilyEntry GetFamily(Family family) {
        long id = family.Id.GetIdValue();
        if(!_families.TryGetValue(id, out var entry)
           || entry._key != family.UniqueId) {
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
        if(!_document.Equals(args.GetDocument())
           || IsPlaneMeasurementRollback(args)) {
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
        var ids = args.GetModifiedElementIds()
            .Concat(args.GetDeletedElementIds())
            .Concat(args.GetAddedElementIds())
            .ToHashSet();
        // Revit может сообщить об откате группы без ID вложенных транзакций.
        if(args.Operation == UndoOperation.TransactionGroupRolledBack) {
            ids.UnionWith(_transactionIds);
        }

        var changed = ids
            .Select(id => (long) id.GetIdValue())
            .ToHashSet();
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

        foreach(long id in _families
                    .Where(pair => changed.Contains(pair.Key) || pair.Value._types.Overlaps(changed))
                    .Select(pair => pair.Key)
                    .ToArray()) {
            _families.Remove(id);
            relevant = true;
        }

        if(!relevant) {
            return false;
        }

        foreach(long id in _openingPlanes
                    .Where(pair => changed.Contains(pair.Key)
                                   || changed.Contains(pair.Value._familyId)
                                   || changed.Contains(pair.Value._typeId)
                                   || (pair.Value._hostId is long host
                                       && changed.Contains(host))
                                   || (pair.Value._hostTypeId is long type
                                       && changed.Contains(type)))
                    .Select(pair => pair.Key)
                    .ToArray()) {
            _openingPlanes.Remove(id);
        }

        return true;
    }

    // Учитывает прежних и новых владельцев переназначенного размера, марки или замка.
    private bool RecordAnnotationOwners(Element element, ElementId id) {
        var previous = _annotations?.GetLinks(id.GetIdValue());
        var current = element is Dimension or IndependentTag
                      || (element is not null and not ElementType
                          && element.Category?.GetBuiltInCategory() == BuiltInCategory.OST_Constraints)
            ? new AnnotationLinks(element)
            : null;
        if(previous is null
           && current is null) {
            return false;
        }

        if(_annotations is not null) {
            _changedIds.Add(id.GetIdValue());
        }

        if(previous?.UnknownLock == true
           || current?.UnknownLock == true) {
            Inputs.InvalidateLocks();
            return true;
        }

        bool relevant = false;
        foreach(long owner in (previous?.Owners ?? [])
                .Concat(current?.Owners ?? [])) {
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
        if(args.Status == RevitAPIEventStatus.Succeeded
           && _document.Equals(args.Document)) {
            bool relevant = false;
            foreach(var id in new[] { args.OriginalFamilyId, args.NewFamilyId }) {
                if(id is not null
                   && id != ElementId.InvalidElementId) {
                    _families.Remove(id.GetIdValue());
                    foreach(long key in _openingPlanes
                                .Where(pair => pair.Value._familyId == id.GetIdValue())
                                .Select(pair => pair.Key)
                                .ToArray()) {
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
            if(element is Dimension or IndependentTag
               || (element is not null and not ElementType
                   && element.Category?.GetBuiltInCategory() == BuiltInCategory.OST_Constraints)) {
                _annotations.Replace(id, new AnnotationLinks(element));
            } else {
                _annotations.Replace(id, null);
            }
        }
    }
}

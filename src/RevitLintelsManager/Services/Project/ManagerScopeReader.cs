using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

using dosymep.Revit;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Revit;
using RevitLintelsManager.Struct;

using static RevitLintelsManager.Services.Revit.RevitElementRead;

namespace RevitLintelsManager.Services.Project;

/// <summary>Захватывает диапазон сессии и читает его снимок в допустимом контексте Revit.</summary>
internal sealed class ManagerScopeReader(
    RevitRepository source,
    IProjectSnapshotReader snapshots,
    IManagerAnalysisService analysis) : IManagerScopeReader {
    private Document _document => source.Document;

    /// <summary>Читает контекст действующего диапазона из проверки исходного документа на Idling.</summary>
    public ManagerScopeStamp CaptureScopeStamp(ManagerScope scope) {
        var uiDocument = source.ActiveUIDocument;
        var selection = scope == ManagerScope.Selected
            ? uiDocument.Selection.GetElementIds()
            : Array.Empty<ElementId>();
        string viewUniqueId = scope == ManagerScope.View
            ? uiDocument.ActiveView?.UniqueId
            : null;
        return CreateScopeStamp(scope, viewUniqueId, selection);
    }

    /// <inheritdoc />
    public bool HasViewMembershipChanged(ManagerDocumentContext context, ManagerConfigSnapshot config) {
        if(context?.ScopeStamp.Scope != ManagerScope.View
           || context.Project.ScopeIds is null) {
            return false;
        }

        using var collector = CreateScopeCollector(ManagerScope.View, source.ActiveUIDocument.ActiveView, []);
        var current = snapshots.GetScopeIds(collector);
        var previous = context.Project.ScopeIds;
        var data = context.Project.ProcessingData;
        if(previous.SetEquals(current)) {
            return false;
        }

        if(data is null) {
            return collector is not null
                   && snapshots.HasMatchingFamilies(collector, config, source.GetReadPhaseId(config));
        }

        return data.MatchOpenings
            .Select(o => o.Element)
            .Concat(
                data.MatchLintels
                    .Select(l => l.Element))
            .Select(element => element.Information.ElementId.Value)
            .Any(id => current.Contains(id) != previous.Contains(id));
    }

    /// <inheritdoc />
    public ManagerDocumentContext ReadDocumentContext(
        UIApplication app,
        ManagerRequest request,
        ManagerSessionState state,
        (View View, ICollection<ElementId> Selection)? initialContext) {
        var activeDocument = app.ActiveUIDocument;
        if(!_document.IsValidObject
           || activeDocument?.Document?.IsValidObject != true
           || !_document.Equals(activeDocument.Document)
           || _document.IsReadOnly
           || _document.IsModifiable) {
            return null;
        }

        var phaseId = source.GetReadPhaseId(state.Config);
        var (view, selection) = initialContext ?? (
            activeDocument.ActiveView,
            request.Scope == ManagerScope.Selected
                ? activeDocument.Selection.GetElementIds()
                : Array.Empty<ElementId>());
        var scope = initialContext.HasValue
            ? ResolveInitialScope(view, selection, state.Config, phaseId)
            : request.Scope;
        using var collector = CreateScopeCollector(scope, view, selection);
        var project = snapshots.ReadScopeSnapshot(state.Config, phaseId, scope, collector);
        var previous = state.AnalysisContext;
        var rows = project.Matches
            .Select(row => {
                LintelCalculation calculation = null;
                if(row.Opening is not null) {
                    project.Calculations.TryGetValue(row.Opening.Element.UniqueId, out calculation);
                }

                var key = new ManagerItemKey(
                    request.DocumentToken,
                    row.Opening?.Element.UniqueId,
                    row.Lintel?.Element.UniqueId);
                if(previous is not null
                   && previous.RowsByKey.TryGetValue(key, out var saved)
                   && saved.Match == row
                   && (row.Opening is null
                       || (previous.Project.Calculations.TryGetValue(key.OpeningUniqueId, out var prior)
                           && calculation == prior))) {
                    return saved;
                }

                return analysis.Analyze(request.DocumentToken, row, calculation, state.Config);
            });
        string viewUniqueId = view?.UniqueId;
        var context = new ManagerDocumentContext(
            request.DocumentToken,
            request.Generation,
            project,
            CreateScopeStamp(scope, viewUniqueId, selection),
            GetRemovedKeys(request),
            rows);
        if(request.Generation == state.Generation
           && request.DocumentToken == state.DocumentToken) {
            state.AnalysisContext = context;
        }

        return context;
    }

    // Уточняет исчезновение по UniqueId, чтобы сохранить состояние после Undo до обновления.
    private IEnumerable<ManagerItemKey> GetRemovedKeys(ManagerRequest request) {
        return request.DeletionCandidates
            .Where(key => key.DocumentToken == request.DocumentToken
                          && (IsMissing(key.OpeningUniqueId)
                              || IsMissing(key.LintelUniqueId)));
    }

    // Проверка выполняется только в исходном документе и в том же запросе, что и чтение диапазона.
    private bool IsMissing(string uniqueId) {
        return uniqueId is not null && _document.GetElement(uniqueId)?.IsValidObject != true;
    }

    // Собирает элементы вида по правилам Revit и проверяет актуальность ID выделения в исходном документе.
    private FilteredElementCollector CreateScopeCollector(
        ManagerScope scope,
        View view,
        ICollection<ElementId> selection) {
        switch(scope) {
            case ManagerScope.Selected:
                var ids = new HashSet<ElementId>(
                    selection
                        .Where(id => id is not null
                                     && id != ElementId.InvalidElementId
                                     && ReadOptional(() => _document.GetElement(id)?.IsValidObject == true)));
                return ids.Count == 0
                    ? null
                    : new FilteredElementCollector(_document, ids);
            case ManagerScope.View:
                return view?.IsValidObject == true
                       && FilteredElementCollector.IsViewValidForElementIteration(
                           _document,
                           view.Id)
                    ? new FilteredElementCollector(_document, view.Id)
                    : null;
            case ManagerScope.Project:
                return new FilteredElementCollector(_document);
            default:
                throw new ArgumentOutOfRangeException(nameof(scope));
        }
    }

    // Проверяет стартовый диапазон теми же фильтрами, что и последующее чтение.
    private ManagerScope ResolveInitialScope(
        View view,
        ICollection<ElementId> selection,
        ManagerConfigSnapshot config,
        ElementId phaseId) {
        if(selection.Count > 0 && HasScopeElements(ManagerScope.Selected)) {
            return ManagerScope.Selected;
        }

        return HasScopeElements(ManagerScope.View) ? ManagerScope.View : ManagerScope.Project;

        bool HasScopeElements(ManagerScope candidate) {
            using var collector = CreateScopeCollector(candidate, view, selection);
            return collector is not null && snapshots.HasMatchingFamilies(collector, config, phaseId);
        }
    }

    // Сохраняет только те признаки контекста, изменение которых влияет на данный диапазон.
    private static ManagerScopeStamp CreateScopeStamp(
        ManagerScope scope,
        string viewUniqueId,
        IEnumerable<ElementId> selection) {
        return new ManagerScopeStamp(
            scope,
            scope == ManagerScope.Project ? null : viewUniqueId,
            scope == ManagerScope.Selected
                ? selection
                    .Where(id => id is not null)
                    .Select(id => (long) id.GetIdValue())
                : Array.Empty<long>());
    }
}

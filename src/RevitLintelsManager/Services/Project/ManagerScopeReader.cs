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

    /// <summary>Запоминает исходные вид и выделение и определяет диапазон по подходящим экземплярам.</summary>
    public ManagerSessionState CaptureInitialState(ManagerConfigSnapshot config) {
        var uiDocument = source.ActiveUIDocument;
        var view = uiDocument.ActiveView;
        var selection = uiDocument.Selection.GetElementIds();
        var phaseId = source.GetReadPhaseId(config);
        var scope = HasScopeElements(ManagerScope.Selected)
            ? ManagerScope.Selected
            : HasScopeElements(ManagerScope.View)
                ? ManagerScope.View
                : ManagerScope.Project;
        return new ManagerSessionState(config, view?.UniqueId, GetSelectionUniqueIds(selection), scope);

        // Метод проверяет стартовый диапазон фильтрами последующего чтения.
        bool HasScopeElements(ManagerScope candidate) {
            using var collector = CreateScopeCollector(candidate, view, selection);
            return collector is not null && snapshots.HasMatchingFamilies(collector, config, phaseId);
        }
    }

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

    /// <summary>Читает снимки выбранного диапазона только из Execute обработчика ExternalEvent.</summary>
    /// <param name="app">Приложение текущего API-вызова.</param>
    /// <param name="request">Неизменяемая идентичность запроса.</param>
    /// <param name="state">Зафиксированные настройки, исходные вид и выделение сессии.</param>
    /// <returns>Независимый контекст или null при чужом/недоступном документе.</returns>
    public ManagerDocumentContext ReadDocumentContext(
        UIApplication app,
        ManagerRequest request,
        ManagerSessionState state) {
        var activeDocument = app.ActiveUIDocument;
        if(!_document.IsValidObject
           || activeDocument?.Document?.IsValidObject != true
           || !_document.Equals(activeDocument.Document)
           || _document.IsReadOnly
           || _document.IsModifiable) {
            return null;
        }

        var phaseId = source.GetReadPhaseId(state.Config);
        var view = activeDocument.ActiveView;
        if(request.UseInitialContext
           && request.Scope == ManagerScope.View) {
            view = state.InitialViewUniqueId is string initialView
                ? ReadOptional(() => _document.GetElement(initialView) as View)
                : null;
        }

        var selection = GetScopeSelection(activeDocument, request, state);
        using var collector = CreateScopeCollector(request.Scope, view, selection);
        var project = snapshots.ReadScopeSnapshot(state.Config, phaseId, request.Scope, collector);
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
            CreateScopeStamp(request.Scope, viewUniqueId, selection),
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

    // Восстанавливает исходные ключи только для первого запроса, затем использует текущее выделение.
    private ICollection<ElementId> GetScopeSelection(
        UIDocument uiDocument,
        ManagerRequest request,
        ManagerSessionState state) {
        if(request.Scope != ManagerScope.Selected) {
            return Array.Empty<ElementId>();
        }

        if(!request.UseInitialContext) {
            return uiDocument.Selection.GetElementIds();
        }

        return state.InitialSelectionUniqueIds
            .Select(key => ReadOptional(() => _document.GetElement(key)?.Id))
            .Where(id => id is not null)
            .ToArray();
    }

    // Сохраняет ключи доступных элементов выделения для чтения стартового диапазона.
    private string[] GetSelectionUniqueIds(IEnumerable<ElementId> selection) {
        return selection
            .Where(id => id is not null && id != ElementId.InvalidElementId)
            .Select(id => ReadOptional(() => _document.GetElement(id)?.UniqueId))
            .Where(key => key is not null)
            .Distinct()
            .ToArray();
    }

    // Сохраняет только те признаки контекста, изменение которых влияет на данный диапазон.
    private static ManagerScopeStamp CreateScopeStamp(
        ManagerScope scope,
        string viewUniqueId,
        IEnumerable<ElementId> selection) {
        return new ManagerScopeStamp(
            scope,
            scope == ManagerScope.View
                ? viewUniqueId
                : null,
            scope == ManagerScope.Selected
                ? selection
                    .Where(id => id is not null)
                    .Select(id => (long) id.GetIdValue())
                : Array.Empty<long>());
    }
}

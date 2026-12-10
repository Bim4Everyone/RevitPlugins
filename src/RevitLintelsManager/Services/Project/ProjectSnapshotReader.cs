using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

using Autodesk.Revit.DB;

using dosymep.Revit;
using dosymep.SimpleServices;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Services.Geometry;
using RevitLintelsManager.Services.Revit;
using RevitLintelsManager.Services.Rules;

using static RevitLintelsManager.Services.Revit.RevitElementRead;
using static RevitLintelsManager.Services.Geometry.RevitGeometry;

namespace RevitLintelsManager.Services.Project;

/// <summary>Собирает независимые снимки элементов и объединяет результаты анализа одного чтения.</summary>
internal sealed class ProjectSnapshotReader(
    RevitRepository source,
    PluginConfig.SystemPluginConfig systemPluginConfig,
    IParamService paramService,
    Func<Document, IGeometryReadContext> openGeometry,
    IPlacementGeometryReader placements,
    IAboveOpeningAnalyzer aboveOpenings,
    ISideBearingAnalyzer sideBearings,
    ILintelFamilyFactsReader lintelFamilyFacts,
    ILintelCalculationService calculation,
    ILintelLockReader lockReader,
    ILocalizationService localization)
    : IProjectSnapshotReader {
    private readonly HashSet<ElementId> _failedFamilies = [];
    private readonly ConditionalWeakTable<ManagerLintelSnapshot, long[]> _lintelOwners = new();

    private ProjectReadCache _cache;
    private Dictionary<OpeningLintelMatch, OpeningLintelMatch> _ends = [];
    private IReadOnlyList<OpeningLintelMatch> _geometricRows;
    private Dictionary<(string, string), OpeningLintelMatch> _locks = [];
    private ElementId _phaseId;
    private ManagerProjectSnapshot _previous;
    private StructureCatalog _structures;

    private Document _document => source.Document;

    /// <inheritdoc />
    public ProjectReadCache TrackDocumentChanges(ManagerConfigSnapshot config) {
        if(_cache is { IsTracking: true }) {
            throw new InvalidOperationException(
                localization.GetLocalizedString("Manager.DocumentTrackingAlreadyStarted"));
        }

        _cache = new ProjectReadCache(_document, config, openGeometry);
        _previous = null;
        lintelFamilyFacts.SessionCache = _cache;
        return _cache;
    }

    /// <inheritdoc />
    public ManagerLintelSnapshot ReadInstalledLintel(
        FamilyInstance instance,
        IGeometryReadContext geometry,
        ManagerConfigSnapshot config) {
        using var worksets = _document.GetWorksetTable();
        var phases = _document.Phases
            .Cast<Phase>()
            .ToDictionary(phase => phase.Id, phase => phase.Name);
        var type = new ProjectFamilyType(instance.Symbol, instance.Symbol.Family, false);
        var lookups = new FamilySnapshotLookups(
            phases,
            id => _document.GetElement(id)?.Name,
            id => worksets.GetWorkset(id)?.Name);
        var element = ReadFamilySnapshot(instance, type, config.FixationParameterName, lookups);
        return ReadLintel(
            (instance, element),
            config.ParameterNames,
            geometry,
            id => _document.GetElement(id)?.UniqueId);
    }

    /// <inheritdoc />
    public bool HasMatchingFamilies(
        FilteredElementCollector collector,
        ManagerConfigSnapshot config,
        ElementId phaseId) {
        return GetMatchingFamilies(collector, new ReadSettings(config, phaseId))
            .Any();
    }

    /// <inheritdoc />
    public HashSet<long> GetScopeIds(FilteredElementCollector collector) {
        using var categories = new ElementMulticategoryFilter(
            systemPluginConfig.DefaultOpeningCats
                .Union(systemPluginConfig.DefaultLintelCats)
                .ToList());
        return collector is null
            ? []
            : collector.WherePasses(categories)
                .OfClass(typeof(FamilyInstance))
                .WhereElementIsNotElementType()
                .ToElementIds()
                .Select(id => (long) id.GetIdValue())
                .ToHashSet();
    }

    /// <inheritdoc />
    public ManagerProjectSnapshot ReadScopeSnapshot(
        ManagerConfigSnapshot config,
        ElementId phaseId,
        ManagerScope scope,
        FilteredElementCollector collector) {
        HashSet<long> scopeIds = null;
        if(scope != ManagerScope.Project) {
            scopeIds = GetScopeIds(collector);
            if(scopeIds.Count == 0) {
                return new ManagerProjectSnapshot([], 0, new Dictionary<string, LintelCalculation>(), null) {
                    ScopeIds = scopeIds
                };
            }
        }

        try {
            return ReadSnapshot(config, phaseId, scopeIds);
        } catch {
            _previous = null;
            throw;
        }
    }

    // Собирает новое поколение из неизменённых снимков и актуальных данных затронутых экземпляров.
    private ManagerProjectSnapshot ReadSnapshot(ManagerConfigSnapshot config, ElementId phaseId, ISet<long> scopeIds) {
        using var analysis = openGeometry(_document);
        analysis.SessionCache = _cache is { IsTracking: true }
            ? _cache
            : null;
        var inputs = analysis.SessionCache?.Inputs;
        var previous = inputs is { FullRead: false } && _phaseId == phaseId
            ? _previous
            : null;
        var old = previous?.ProcessingData;
        if(old is null) {
            inputs?.ResetCatalog();
        }

        if(old is null
           || inputs.LocksChanged) {
            _locks.Clear();
            _ends.Clear();
        }

        bool wasComplete = _failedFamilies.Count == 0;
        var changedIds = _failedFamilies
            .Concat(inputs?.Dirty ?? [])
            .ToHashSet();
        _failedFamilies.Clear();
        var dirty = changedIds
            .Select(id => (long) id.GetIdValue())
            .ToHashSet();
        var openings = old?.MatchOpenings
                           .Where(o => !dirty.Contains(o.Element.Information.ElementId.Value))
                           .ToList()
                       ?? [];
        var lintels = old?.MatchLintels
                          .Where(l => !dirty.Contains(l.Element.Information.ElementId.Value))
                          .ToList()
                      ?? [];
        if(old is not null) {
            foreach(var opening in openings) {
                string key = opening.Element.UniqueId;
                if(old.OpeningPlanes.TryGetValue(key, out var plane)) {
                    analysis.ProcessingData.OpeningPlanes.Add(key, plane);
                }
            }
        }

        var changed = changedIds
            .Where(id => _document.GetElement(id) is not null)
            .ToArray();
        foreach(var id in changedIds) {
            inputs?.ForgetInstance(id);
        }

        using var families = old is null
            ? new FilteredElementCollector(_document)
            : changed.Length > 0
                ? new FilteredElementCollector(_document, changed)
                : null;
        var settings = new ReadSettings(config, phaseId);
        int retainedOpenings = openings.Count;
        ReadFamilySnapshots(families, settings, (openings, lintels), analysis);
        var catalog = old is not null && !inputs.StructuresChanged
            ? _structures
            : UpdateStructures(settings, analysis, old is null ? null : inputs.ChangedStructures);
        var aboveById = CompleteOpeningCuts(analysis, (openings, retainedOpenings), catalog, phaseId);
        bool complete = _failedFamilies.Count == 0;
        var seeds = scopeIds is null
            ? null
            : openings
                .Select(o => o.Element)
                .Concat(
                    lintels
                        .Select(l => l.Element))
                .Where(element => element.Information.ElementId is long id && scopeIds.Contains(id))
                .Select(element => element.UniqueId)
                .ToHashSet();
        var data = analysis.ProcessingData;
        data.MatchOpenings = openings.AsReadOnly();
        data.MatchLintels = lintels.AsReadOnly();
        bool sameOpenings = old is not null
                            && openings.Count == old.MatchOpenings.Count
                            && openings
                                .SequenceEqual(old.MatchOpenings);
        data.OpeningCenters = sameOpenings
            ? old.OpeningCenters
            : new MatchColumns<ManagerOpeningSnapshot>(
                openings
                    .Where(o => o.Geometry?.Cut is not null),
                opening => opening.Geometry.Cut.TargetPlanes.Center);
        if(old is not null) {
            foreach(var pair in old.MatchHostBounds) {
                var bounds = pair.Value;
                if(inputs.StructuresChanged) {
                    var host = _document.GetElement(pair.Key);
                    if(host is null
                       || inputs.ChangedStructures
                           .Contains(host.Id)) {
                        bounds = ReadOptional(() => analysis.GetBounds(host));
                    }
                }

                data.MatchHostBounds.Add(pair.Key, bounds);
            }
        }

        GeometryBounds HostBounds(string key) {
            if(!data.MatchHostBounds.TryGetValue(key, out var bounds)) {
                data.MatchHostBounds[key] = bounds = ReadOptional(() => analysis.GetBounds(_document.GetElement(key)));
            }

            return bounds;
        }

        var search = new OpeningLintelMatcher.Search(config.MatchLimits, _lengthEpsilon, HostBounds);
        var geometricRows = old is not null && complete && wasComplete
            ? OpeningLintelMatcher.Update((old, _geometricRows), (openings, lintels), dirty, search)
            : OpeningLintelMatcher.Match((openings, lintels), search, !complete);
        var matches = ReadMatchedRows(analysis, geometricRows, seeds, (config.MatchLimits, complete));
        var calculations = UpdateCalculations(settings, analysis, (matches, previous), catalog, aboveById);
        data.EndWalls = catalog == _structures && old is not null
            ? old.EndWalls
            : catalog.EndWalls
                .Select(wall => new EndWallSnapshot(wall.UniqueId, wall.Bounds, wall.Concrete))
                .ToList();
        var checkedEnds = UpdateRetainedEnds(analysis, matches);
        var result = new ManagerProjectSnapshot(
            checkedEnds,
            _failedFamilies.Count + catalog.UnreadableCount,
            calculations,
            data) { ScopeIds = scopeIds };
        _geometricRows = geometricRows;
        _structures = catalog;
        _phaseId = phaseId;
        analysis.SessionCache?.AcceptSnapshot(data.MatchLintels);
        _previous = result;
        return result;
    }

    // Завершает вырезы новых и изменённых проёмов перед поиском пар.
    private Dictionary<string, AboveOpeningFacts> CompleteOpeningCuts(
        IGeometryReadContext analysis,
        (List<ManagerOpeningSnapshot> Openings, int Retained) snapshot,
        StructureCatalog catalog,
        ElementId phaseId) {
        (var openings, int retained) = snapshot;
        var openCuts = openings
            .Skip(retained)
            .Where(opening => opening.Geometry?.OpenTop is not null)
            .ToList();
        var aboveById = aboveOpenings.ReadAboveOpenings(
                analysis,
                openCuts,
                (catalog.Upper, catalog.UpperIncomplete, catalog.MasonryIncomplete),
                phaseId)
            .ToDictionary(facts => facts.OpeningId);
        for(int i = retained; i < openings.Count; i++) {
            var opening = openings[i];
            if(aboveById.TryGetValue(opening.Element.UniqueId, out var facts)
               && facts.ConfirmedCut is { } cut) {
                openings[i] = opening.WithConfirmedCut(cut);
            }
        }

        return aboveById;
    }

    // Заменяет изменённые конструкции по ID, сохраняя числовые рамки остальных.
    private StructureCatalog UpdateStructures(
        ReadSettings settings,
        IGeometryReadContext analysis,
        IReadOnlyCollection<ElementId> changed) {
        var catalog = new StructureCatalog();
        if(_structures is { UpperIncomplete: true } or { MasonryIncomplete: true }
           or { SidesIncomplete: true } or { UnreadableCount: > 0 }) {
            changed = null;
        }

        if(changed is not null) {
            var ids = changed
                .Select(id => (long) id.GetIdValue())
                .ToHashSet();
            catalog.Upper.AddRange(
                _structures.Upper
                    .Where(s => !ids.Contains(s.Id)));
            catalog.Sides.AddRange(
                _structures.Sides
                    .Where(s => !ids.Contains(s.Id)));
            catalog.EndWalls.AddRange(
                _structures.EndWalls
                    .Where(s => !ids.Contains(s.Id)));
        }

        catalog.UnreadableCount = ReadProjectStructures(settings, catalog, analysis, changed);
        return catalog;
    }

    // Заново измеряет кладку и опирания только при изменении исходных данных расчёта проёма.
    private IReadOnlyDictionary<string, LintelCalculation> UpdateCalculations(
        ReadSettings settings,
        IGeometryReadContext analysis,
        (IReadOnlyList<OpeningLintelMatch> Current, ManagerProjectSnapshot Previous) rows,
        StructureCatalog catalog,
        Dictionary<string, AboveOpeningFacts> aboveById) {
        var config = settings.Config;
        (var matches, var previous) = rows;
        var previousOpenings = previous?.Matches
            .Where(row => row.Opening is not null)
            .ToDictionary(row => row.Opening);
        var family = analysis.ProcessingData.LintelFamily;
        bool sameDesign = family?.HasSameDesignInputs(previous?.ProcessingData.LintelFamily) == true
                          && catalog.UpperIncomplete == _structures.UpperIncomplete
                          && catalog.MasonryIncomplete == _structures.MasonryIncomplete
                          && catalog.SidesIncomplete == _structures.SidesIncomplete;
        var calculations = new Dictionary<string, LintelCalculation>();
        var designRows = new List<OpeningLintelMatch>();
        foreach(var row in matches
                    .Where(row => row.Opening is not null)) {
            string key = row.Opening.Element.UniqueId;
            if(sameDesign
               && previousOpenings.TryGetValue(row.Opening, out var prior)
               && prior.Lintel is null == row.Lintel is null
               && previous.Calculations.TryGetValue(key, out var saved)) {
                calculations.Add(key, saved);
            } else {
                designRows.Add(row);
            }
        }

        if(designRows.Count == 0) {
            return calculations;
        }

        var rowOpenings = designRows
            .Select(row => row.Opening)
            .Where(opening => !aboveById.ContainsKey(opening.Element.UniqueId))
            .ToList();
        var above = aboveOpenings.ReadAboveOpenings(
            analysis,
            rowOpenings,
            (catalog.Upper, catalog.UpperIncomplete, catalog.MasonryIncomplete),
            settings.PhaseId);
        foreach(var facts in above) {
            aboveById.Add(facts.OpeningId, facts);
        }
        var bearingOpenings = designRows
            .Where(row => row.Opening.Geometry?.TopCenter is not null
                          && (!aboveById.TryGetValue(row.Opening.Element.UniqueId, out var facts)
                              || !facts.CanSkipLintelDesign(
                                  row.Lintel is not null,
                                  config.MinimalHeightAboveOpeningMm)))
            .Select(row => row.Opening)
            .ToList();
        var sides = sideBearings.ReadSideBearings(
            analysis,
            bearingOpenings,
            (catalog.Sides, catalog.SidesIncomplete),
            config);
        foreach(var pair in ReadCalculations(designRows, (aboveById, sides), config, family)) {
            calculations.Add(pair.Key, pair.Value);
        }

        return calculations;
    }

    // Повторно проверяет фактические концы только у обновлённых пар.
    private IReadOnlyList<OpeningLintelMatch> UpdateRetainedEnds(
        IGeometryReadContext analysis,
        IReadOnlyList<OpeningLintelMatch> matches) {
        var data = analysis.ProcessingData;
        var family = data.LintelFamily;
        var changedEnds = matches
            .Where(row => !_ends.ContainsKey(row))
            .ToList();
        var checkedEnds = sideBearings.ReadRetainedEnds(
            analysis,
            changedEnds,
            data.EndWalls,
            (family?.FamilyId, family?.FamilyLeftSign));
        for(int i = 0; i < changedEnds.Count; i++) {
            _ends.Add(changedEnds[i], checkedEnds[i]);
        }

        _ends = matches
            .ToDictionary(row => row, row => _ends[row]);
        return matches
            .Select(row => _ends[row])
            .ToList();
    }

    // Восстанавливает пару при неполном вырезе только по однозначной прямой связи двух центральных ссылок.
    private IReadOnlyList<OpeningLintelMatch> ReadMatchedRows(
        IGeometryReadContext geometry,
        IReadOnlyList<OpeningLintelMatch> rows,
        ISet<string> scope,
        (MatchLimits Limits, bool Complete) matching) {
        var visible = rows
            .Where(row => scope is null
                          || scope.Contains(row.Opening?.Element.UniqueId)
                          || scope.Contains(row.Lintel?.Element.UniqueId))
            .ToList();
        var candidates = matching.Complete
            ? OpeningLintelMatcher.FindLockCandidates(rows, matching.Limits, _lengthEpsilon)
                .ToList()
            : [];
        var inputs = visible
            .Concat(candidates)
            .ToList();
        PrepareProcessingData(geometry, inputs);
        var changed = inputs
            .Where(row => !_locks.TryGetValue(RowKey(row), out var prior)
                          || !row.HasSameMatch(prior))
            .ToList();
        foreach(var row in lockReader.ReadLocks(geometry, changed)) {
            _locks[RowKey(row)] = row;
        }

        var checkedRows = inputs
            .Select(row => _locks[RowKey(row)])
            .ToList();
        _locks = checkedRows
            .Distinct()
            .ToDictionary(RowKey);
        var locked = checkedRows
            .Skip(visible.Count)
            .Where(row => row.LockFacts is
                { State: LintelLockState.Confirmed, DependencyIds.Count: 1 })
            .ToList();
        var byOpening = locked
            .ToLookup(row => row.Opening);
        var byLintel = locked
            .ToLookup(row => row.Lintel);
        var partners = new Dictionary<string, OpeningLintelMatch>();
        foreach(var row in locked
                    .Where(row => byOpening[row.Opening]
                                      .Count()
                                  == 1
                                  && byLintel[row.Lintel]
                                      .Count()
                                  == 1)) {
            partners.Add(row.Opening.Element.UniqueId, row);
            partners.Add(row.Lintel.Element.UniqueId, row);
        }

        return checkedRows
            .Take(visible.Count)
            .Select(row => partners.TryGetValue(
                row.Opening?.Element.UniqueId ?? row.Lintel.Element.UniqueId,
                out var pair)
                ? pair
                : row)
            .Distinct()
            .ToList();
    }

    // Пара и каждая из раздельных строк имеют разные ключи при поиске замков.
    private static (string, string) RowKey(OpeningLintelMatch row) {
        return (row.Opening?.Element.UniqueId, row.Lintel?.Element.UniqueId);
    }

    // Собирает аннотации всех владельцев, включая вложенные экземпляры.
    private void PrepareProcessingData(IGeometryReadContext geometry, IReadOnlyList<OpeningLintelMatch> matches) {
        var owners = new HashSet<long>();
        foreach(var match in matches) {
            if(match.Opening is { } opening) {
                owners.Add(opening.Element.Information.ElementId.Value);
            }

            if(match.Lintel is { } lintel) {
                owners.UnionWith(
                    _lintelOwners.GetValue(
                        lintel,
                        item => {
                            var instance = _document.GetElement(item.Element.UniqueId);
                            var ids = geometry.GetGeometryOwners(instance)
                                .OfType<FamilyInstance>()
                                .Select(f => f.Id)
                                .ToList();
                            foreach(var id in ids) {
                                geometry.SessionCache?.Inputs.TrackLintelOwner(instance.Id, id);
                            }

                            return ids
                                .Select(id => (long) id.GetIdValue())
                                .ToArray();
                        }));
            }
        }

        geometry.ProcessingData.Annotations = geometry.SessionCache?.ReadAnnotations(owners)
                                              ?? LintelAnnotationIndex.Read(_document, owners);
    }

    // Для каждой стены выреза читает тип и толщину один раз, включая партнёров вне диапазона.
    private IReadOnlyDictionary<string, LintelCalculation> ReadCalculations(
        IReadOnlyList<OpeningLintelMatch> matches,
        (IReadOnlyDictionary<string, AboveOpeningFacts> AboveById, IReadOnlyList<OpeningBearingFacts> Sides) facts,
        ManagerConfigSnapshot config,
        LintelFamilyFacts family) {
        var byOpening = new Dictionary<string, LintelCalculation>();
        if(!matches
               .Any(row => row.Opening is not null)) {
            return byOpening;
        }

        var byWall = new Dictionary<string, ManagerWallSnapshot>();
        var sidesById = facts.Sides
            .ToDictionary(bearing => bearing.OpeningId);
        foreach(var match in matches
                    .Where(row => row.Opening is not null)) {
            var opening = match.Opening;
            string id = opening.Element.UniqueId;
            string cutWallId = opening.CutWallUniqueId;
            ManagerWallSnapshot wall = null;
            if(cutWallId is not null
               && !byWall.TryGetValue(cutWallId, out wall)) {
                wall = ReadOptional(() => ReadCutWall(cutWallId));
                byWall.Add(cutWallId, wall);
            }

            facts.AboveById.TryGetValue(id, out var upper);
            sidesById.TryGetValue(id, out var bearing);
            byOpening.Add(id, calculation.Calculate(match, (wall, upper, bearing), family, config));
        }

        return byOpening;
    }

    // Читает тип и толщину фактической стены выреза.
    private ManagerWallSnapshot ReadCutWall(string id) {
        if(_document.GetElement(id) is not Wall wall) {
            return null;
        }

        double? width = ReadOptional<double?>(() => ToMillimeters(wall.Width));
        return new ManagerWallSnapshot(id, wall.WallType?.UniqueId, width);
    }

    // Материализует экземпляры области с переиспользованием справочных данных за одно чтение.
    private void ReadFamilySnapshots(
        FilteredElementCollector collector,
        ReadSettings settings,
        (ICollection<ManagerOpeningSnapshot> Openings, ICollection<ManagerLintelSnapshot> Lintels) snapshots,
        IGeometryReadContext analysis) {
        var config = settings.Config;
        (var openings, var lintels) = snapshots;
        var phaseNames = _document.Phases
            .Cast<Phase>()
            .ToDictionary(item => item.Id, item => item.Name);
        var elementNames = new Dictionary<ElementId, string>();
        var elementKeys = new Dictionary<ElementId, string>();
        var worksetNames = new Dictionary<WorksetId, string>();
        using var worksets = _document.GetWorksetTable();
        Func<ElementId, string> readElementName = id => _document.GetElement(id)?.Name;
        Func<ElementId, string> readElementKey = id => _document.GetElement(id)?.UniqueId;
        Func<WorksetId, string> readWorksetName = id => worksets.GetWorkset(id)?.Name;
        Func<ElementId, string> getElementName = id => id is null || id == ElementId.InvalidElementId
            ? null
            : GetCachedName(id, elementNames, readElementName);
        Func<ElementId, string> getElementKey = id => id is null || id == ElementId.InvalidElementId
            ? null
            : GetCachedName(id, elementKeys, readElementKey);
        Func<WorksetId, string> getWorksetName = id => id is null
            ? null
            : GetCachedName(id, worksetNames, readWorksetName);
        var lookups = new FamilySnapshotLookups(phaseNames, getElementName, getWorksetName);

        void RecordFailure(ElementId id) {
            _failedFamilies.Add(id);
            analysis.SessionCache?.Inputs.TrackUnreadable(id);
        }

        var candidates = collector is null
            ? []
            : GetMatchingFamilies(collector, settings, RecordFailure, analysis)
                .ToList();
        if(candidates.Count == 0
           && openings.Count == 0
           && lintels.Count == 0) {
            return;
        }

        string sample = lintels
            .Select(lintel => (Id: lintel.Element.Information.ElementId.Value, lintel.Element.UniqueId))
            .Concat(
                candidates
                    .Where(c => !c.Type.IsOpening)
                    .Select(c => (Id: (long) c.Instance.Id.GetIdValue(), c.Instance.UniqueId)))
            .OrderBy(item => item.Id)
            .FirstOrDefault()
            .UniqueId;
        analysis.ProcessingData.LintelFamily = lintelFamilyFacts.ReadLintelFamilyFacts(config, sample);
        analysis.ReadOpeningPlanes(
            candidates
                .Where(candidate => candidate.Type.IsOpening)
                .Select(candidate => candidate.Instance));
        var nearbyWalls = IndexNearbyRuleWalls(
            analysis,
            candidates
                .Where(candidate => candidate.Type.IsOpening)
                .Select(candidate => candidate.Instance),
            config,
            settings.PhaseId);
        foreach((var instance, var type, string hostId, double? widthMm) in candidates) {
            try {
                var element = ReadFamilySnapshot(instance, type, config.FixationParameterName, lookups);
                if(type.IsOpening) {
                    var opening = ReadOpening(
                        (instance, hostId, widthMm),
                        element,
                        config,
                        (analysis, nearbyWalls[instance.Id]));
                    if(opening is not null) {
                        openings.Add(opening);
                        analysis.SessionCache?.Inputs.IncludeCutBounds(instance.Id, opening.Geometry);
                        foreach(string key in opening.CutWallIds) {
                            analysis.SessionCache?.Inputs.AddDependency(instance.Id, _document.GetElement(key)?.Id);
                        }
                    }
                } else {
                    lintels.Add(ReadLintel((instance, element), config.ParameterNames, analysis, getElementKey));
                }
            } catch(Exception exception) when(IsElementReadException(exception)) {
                RecordFailure(instance.Id);
            }
        }
    }

    // Проверяет стены и диапазоны только для проёмов. Перемычки отбирает по семейству и стадии.
    private IEnumerable<(FamilyInstance Instance, ProjectFamilyType Type, string HostId, double? WidthMm)>
        GetMatchingFamilies(
            FilteredElementCollector collector,
            ReadSettings settings,
            Action<ElementId> unreadable = null,
            IGeometryReadContext geometry = null) {
        var config = settings.Config;
        using var categories = new ElementMulticategoryFilter(
            systemPluginConfig.DefaultOpeningCats
                .Union(systemPluginConfig.DefaultLintelCats)
                .ToList());
        var openingFamilies = new HashSet<string>(
            config.OpeningFamilies
                .Select(family => family.UniqueId));
        var concreteWallTypeIds = GetConcreteWallTypeIds(config);
        var types = new Dictionary<ElementId, ProjectFamilyType>();
        var wallTypeKeys = new Dictionary<ElementId, string>();
        var placementRules = PlacementRuleLookup.For(config);
        string widthParameter = config.OpeningWidthParameterName;
        Func<ElementId, string> readWallTypeKey = id =>
            ReadOptional(() => (_document.GetElement(id) as WallType)?.UniqueId);
        collector.WherePasses(categories).OfClass(typeof(FamilyInstance)).WhereElementIsNotElementType();
        foreach(FamilyInstance instance in collector) {
            ProjectFamilyType type;
            string hostId = null;
            double? widthMm = null;
            try {
                var typeId = instance.GetTypeId();
                if(typeId is null
                   || typeId == ElementId.InvalidElementId) {
                    unreadable?.Invoke(instance.Id);
                    continue;
                }

                if(!types.TryGetValue(typeId, out type)) {
                    type = ResolveProjectFamilyType(typeId, openingFamilies, config.LintelFamily.UniqueId);
                    types.Add(typeId, type);
                }

                if(type is null) {
                    continue;
                }

                geometry?.SessionCache?.Inputs.TrackInstance(instance, type.IsOpening, geometry);
                if(!ExistsOnPhase(instance, settings.PhaseId)) {
                    continue;
                }

                if(type.IsOpening) {
                    var host = ReadOptional(() => instance.Host as Wall);
                    var hostTypeId = ReadOptional(() => host?.GetTypeId());
                    if(hostTypeId is not null
                       && concreteWallTypeIds.Contains(hostTypeId)) {
                        continue;
                    }

                    string wallTypeKey = hostTypeId is null || hostTypeId == ElementId.InvalidElementId
                        ? null
                        : GetCachedName(hostTypeId, wallTypeKeys, readWallTypeKey);
                    if(!placementRules.HasWallType(wallTypeKey)) {
                        continue;
                    }

                    widthMm = ReadOptional(() => paramService.ReadLengthMm(instance, type.Symbol, widthParameter));
                    if(placementRules.Resolve(wallTypeKey, widthMm).Issue == CalculationIssueCode.NoWidthRule) {
                        continue;
                    }

                    hostId = ReadOptional(() => host?.UniqueId);
                }
            } catch(Exception exception) when(IsElementReadException(exception)) {
                unreadable?.Invoke(instance.Id);
                continue;
            }

            yield return (instance, type, hostId, widthMm);
        }
    }

    // Разрешает только настроенные типы стен ЖБ в исходном документе.
    private HashSet<ElementId> GetConcreteWallTypeIds(ManagerConfigSnapshot config) {
        return config.ReinforcedConcreteTypes
            .Where(type => type.Resolution == StructureTypeResolution.Resolved && type.Settings?.IsWallType() == true)
            .Select(type => _document.GetElement(type.UniqueId))
            .OfType<WallType>()
            .Select(type => type.Id)
            .ToHashSet();
    }

    // Сопоставляет тип с настроенным семейством по UniqueId.
    private ProjectFamilyType ResolveProjectFamilyType(
        ElementId typeId,
        HashSet<string> openingFamilies,
        string lintelFamily) {
        if(_document.GetElement(typeId) is not FamilySymbol symbol
           || symbol.Family is not Family family
           || symbol.Category is not Category category) {
            return null;
        }

        string familyId = family.UniqueId;
        var categoryId = category.GetBuiltInCategory();
        bool isOpening = openingFamilies.Contains(familyId)
                         && systemPluginConfig.DefaultOpeningCats
                             .Contains(categoryId);
        bool isLintel = familyId == lintelFamily
                        && systemPluginConfig.DefaultLintelCats
                            .Contains(categoryId);
        return isOpening || isLintel
            ? new ProjectFamilyType(symbol, family, isOpening)
            : null;
    }

    // Материализует сведения элемента, оставляя недоступные поля пустыми.
    private ManagerFamilySnapshot ReadFamilySnapshot(
        FamilyInstance instance,
        ProjectFamilyType type,
        string fixationParameterName,
        FamilySnapshotLookups lookups) {
        var groupId = ReadOptional(() => instance.GroupId);
        bool? isInGroup = groupId is null
            ? null
            : groupId != ElementId.InvalidElementId;
        string groupName = isInGroup == true
            ? ReadOptional(() => lookups.ElementName(groupId))
            : null;
        var information = new ManagerElementInfo(
            type.FamilyName,
            ReadOptional(() => lookups.WorksetName(instance.WorksetId)),
            ReadOptional(() => lookups.ElementName(instance.LevelId)),
            groupName,
            ReadOptional(() => paramService.ReadFixation(instance, fixationParameterName)),
            instance.Id.GetIdValue(),
            phases: ReadPhases(instance, lookups.PhaseNames),
            isInGroup: isInGroup);
        return new ManagerFamilySnapshot(
            instance.UniqueId,
            type.FamilyUniqueId,
            type.TypeUniqueId,
            type.TypeName,
            information);
    }

    // Сохраняет хост Revit и подтверждённую стену выреза отдельно.
    private ManagerOpeningSnapshot ReadOpening(
        (FamilyInstance Instance, string HostId, double? WidthMm) candidate,
        ManagerFamilySnapshot element,
        ManagerConfigSnapshot config,
        (IGeometryReadContext Analysis, IEnumerable<Wall> NearbyWalls) cut) {
        (var instance, string hostId, double? widthMm) = candidate;
        double? headHeightMm = ReadOptional(() => paramService.ReadOpeningHeadHeightMm(instance));
        (var wall, var geometry) = placements.ReadAdjacentOpeningGeometry(
            cut.Analysis,
            instance,
            (widthMm, headHeightMm),
            cut.NearbyWalls);
        string cutWallId = wall?.UniqueId ?? hostId;
        if(wall is not null
           && cutWallId != hostId
           && PlacementRuleLookup.For(config)
               .Resolve(wall.WallType.UniqueId, widthMm)
               .Issue
           == CalculationIssueCode.NoWidthRule) {
            return null;
        }

        string level = ReadOptional(() => (_document.GetElement(instance.LevelId) as Level)?.UniqueId);
        double? height = geometry?.Cut?.Height ?? geometry?.OpenTop?.JambHeight;
        double? heightMm = height.HasValue
            ? ToMillimeters(height.Value)
            : null;
        return new ManagerOpeningSnapshot(element, hostId, widthMm, heightMm, geometry, level, cutWallId) {
            HeadHeightMm = headHeightMm
        };
    }

    // Индексирует пересечения рамок проёмов и стен нужной стадии один раз за расчёт диапазона.
    private ILookup<ElementId, Wall> IndexNearbyRuleWalls(
        IGeometryReadContext analysis,
        IEnumerable<FamilyInstance> instances,
        ManagerConfigSnapshot config,
        ElementId phaseId) {
        var openings = instances
            .Select(i => (i.Id, Bounds: analysis.GetBounds(i)))
            .Where(i => i.Bounds is not null)
            .ToArray();
        var pairs = new List<(ElementId Opening, Wall Wall)>();
        if(openings.Length > 0) {
            var index = new MatchColumns<(ElementId Id, GeometryBounds Bounds)>(openings, item => item.Bounds.Min);
            double margin = openings
                                .Max(item => Math.Max(
                                    item.Bounds.Max.X - item.Bounds.Min.X,
                                    item.Bounds.Max.Y - item.Bounds.Min.Y))
                            + _lengthEpsilon;
            var rules = PlacementRuleLookup.For(config);
            var concrete = config.ReinforcedConcreteTypes
                .Select(type => type.UniqueId)
                .ToHashSet();
            using var outline = new Outline(
                new XYZ(
                    openings
                        .Min(o => o.Bounds.Min.X),
                    openings
                        .Min(o => o.Bounds.Min.Y),
                    openings
                        .Min(o => o.Bounds.Min.Z)),
                new XYZ(
                    openings
                        .Max(o => o.Bounds.Max.X),
                    openings
                        .Max(o => o.Bounds.Max.Y),
                    openings
                        .Max(o => o.Bounds.Max.Z)));
            using var nearby = new BoundingBoxIntersectsFilter(outline, _lengthEpsilon);
            using var collector = new FilteredElementCollector(_document);
            foreach(Wall wall in collector.OfClass(typeof(Wall)).WherePasses(nearby)) {
                string typeId = ReadOptional(() => wall.WallType?.UniqueId);
                if(!rules.HasWallType(typeId)
                   || concrete.Contains(typeId)
                   || !ReadOptional(() => ExistsOnPhase(wall, phaseId))
                   || analysis.GetBounds(wall) is not { } bounds) {
                    continue;
                }

                foreach(var item in index.Within(bounds, margin)) {
                    if(bounds.Overlaps(item.Bounds.Min, item.Bounds.Max, _lengthEpsilon)) {
                        pairs.Add((item.Id, wall));
                    }
                }
            }
        }

        return pairs
            .ToLookup(pair => pair.Opening, pair => pair.Wall);
    }

    // Читает настроенные параметры перемычки без вычисления опирания и креплений.
    private ManagerLintelSnapshot ReadLintel(
        (FamilyInstance Instance, ManagerFamilySnapshot Element) lintel,
        IReadOnlyDictionary<LintelParameterRole, string> parameterNames,
        IGeometryReadContext analysis,
        Func<ElementId, string> getElementKey) {
        (var instance, var element) = lintel;

        double? Length(LintelParameterRole role) =>
            ReadOptional(() => paramService.ReadLengthMm(instance, null, parameterNames[role]));

        int? Flag(LintelParameterRole role) =>
            ReadOptional(() => paramService.ReadYesNo(instance, parameterNames[role])) switch {
                true => 1,
                false => 0,
                _ => null
            };

        return new ManagerLintelSnapshot(
            element,
            Length(LintelParameterRole.Width),
            Length(LintelParameterRole.Thickness),
            Length(LintelParameterRole.LeftOffset),
            Length(LintelParameterRole.RightOffset),
            Flag(LintelParameterRole.LeftCorner),
            Flag(LintelParameterRole.RightCorner),
            Flag(LintelParameterRole.LeftWelding),
            Flag(LintelParameterRole.RightWelding),
            placements.ReadLintelGeometry(analysis, instance),
            ReadOptional(() => getElementKey(instance.LevelId)),
            ReadOptional(() => getElementKey(instance.CreatedPhaseId)));
    }

    // Читает стены и экземпляры настроенных конструкций в одном проходе по допустимым категориям.
    private int ReadProjectStructures(
        ReadSettings settings,
        StructureCatalog catalog,
        IGeometryReadContext geometry,
        IReadOnlyCollection<ElementId> changed) {
        var config = settings.Config;
        var concrete = new HashSet<string>(
            config.ReinforcedConcreteTypes
                .Select(type => type.UniqueId));
        concrete.Remove(null);
        var steel = new HashSet<string>(
            config.SteelTypes
                .Select(type => type.UniqueId));
        steel.Remove(null);
        var concreteCategories = new HashSet<string>(
            config.ReinforcedConcreteTypes
                .Select(type => type.Settings.Category));
        var selectedCategories = new HashSet<string>(concreteCategories);
        selectedCategories.UnionWith(
            config.SteelTypes
                .Select(type => type.Settings.Category));
        var placementRules = PlacementRuleLookup.For(config);
        var categories = systemPluginConfig.ReinforcedConcreteCategories
            .Union(systemPluginConfig.SteelCategories)
            .Where(category => category is BuiltInCategory.OST_Floors
                                   or BuiltInCategory.OST_StructuralFraming
                                   or BuiltInCategory.OST_Walls
                               || selectedCategories.Contains(category.ToString()));
        using var filter = new ElementMulticategoryFilter(
            categories
                .ToList());
        var remaining = changed?
            .Where(id => _document.GetElement(id) is not null)
            .ToList();
        if(remaining?.Count == 0) {
            return 0;
        }

        using var collector = remaining is null
            ? new FilteredElementCollector(_document)
            : new FilteredElementCollector(_document, remaining);
        var typeKeys = new Dictionary<ElementId, string>();
        int unreadableCount = 0;
        foreach(var element in collector.WherePasses(filter).WhereElementIsNotElementType()) {
            bool possibleUpper = true;
            bool possibleMasonry = element is Wall;
            bool possibleSide = selectedCategories.Count > 0;
            try {
                var category = element.Category.GetBuiltInCategory();
                bool upperCategory = category is BuiltInCategory.OST_Floors or BuiltInCategory.OST_StructuralFraming;
                possibleUpper = upperCategory || concreteCategories.Contains(category.ToString());
                possibleSide = category == BuiltInCategory.OST_Walls
                               || selectedCategories.Contains(category.ToString());
                var typeId = element.GetTypeId();
                if(!typeKeys.TryGetValue(typeId, out string typeKey)) {
                    typeKey = typeId == ElementId.InvalidElementId
                        ? null
                        : _document.GetElement(typeId)?.UniqueId;
                    typeKeys.Add(typeId, typeKey);
                }

                bool isConcrete = concrete.Contains(typeKey);
                bool isSteel = steel.Contains(typeKey);
                bool isWall = element is Wall;
                bool isMasonry = isWall && !isConcrete && !isSteel && placementRules.HasWallType(typeKey);
                possibleUpper = upperCategory || isConcrete || (possibleUpper && typeKey is null);
                possibleMasonry = isMasonry || (isWall && typeKey is null);
                possibleSide = isConcrete || isSteel || isMasonry || (possibleSide && typeKey is null);
                if(!possibleUpper
                   && !possibleSide
                   && !isWall) {
                    continue;
                }

                if(!ExistsOnPhase(element, settings.PhaseId)) {
                    continue;
                }

                if(typeKey is null) {
                    catalog.UpperIncomplete |= possibleUpper;
                    catalog.MasonryIncomplete |= possibleMasonry;
                    catalog.SidesIncomplete |= possibleSide;
                } else {
                    var bounds = ReadOptional(() => geometry.GetOwnerEnvelope(element));
                    geometry.SessionCache?.Inputs.TrackStructure(element, bounds, geometry);
                    var candidate = new StructureCandidate(
                        element.Id.GetIdValue(),
                        element.UniqueId,
                        category,
                        isConcrete,
                        isSteel,
                        bounds);
                    if(possibleUpper || isMasonry) {
                        catalog.Upper.Add(candidate);
                    }

                    if(possibleSide) {
                        catalog.Sides.Add(candidate);
                    }

                    if(isWall) {
                        catalog.EndWalls.Add(candidate);
                    }
                }
            } catch(Exception exception) when(IsElementReadException(exception)) {
                catalog.UpperIncomplete |= possibleUpper;
                catalog.MasonryIncomplete |= possibleMasonry;
                catalog.SidesIncomplete |= possibleSide;
                unreadableCount++;
            }
        }

        return unreadableCount;
    }

    // Стадию New или Existing Revit определяет независимо от фильтра стадий активного вида.
    private static bool ExistsOnPhase(Element element, ElementId phaseId) {
        return element.GetPhaseStatus(phaseId) is ElementOnPhaseStatus.Existing or ElementOnPhaseStatus.New;
    }

    // Различает неназначенную стадию и недоступные сведения о ней.
    private static ManagerElementPhases ReadPhases(Element element, IReadOnlyDictionary<ElementId, string> names) {
        string Name(ElementId id) =>
            id is null
                ? null
                : id == ElementId.InvalidElementId
                    ? string.Empty
                    : names.TryGetValue(id, out string name)
                        ? name
                        : null;

        var created = ReadOptional(() => element.CreatedPhaseId);
        var demolished = ReadOptional(() => element.DemolishedPhaseId);
        return new ManagerElementPhases(
            Name(created),
            Name(demolished),
            created?.GetIdValue(),
            demolished?.GetIdValue());
    }

    private readonly struct ReadSettings(ManagerConfigSnapshot config, ElementId phaseId) {
        public ManagerConfigSnapshot Config { get; } = config;
        public ElementId PhaseId { get; } = phaseId;
    }

    private readonly struct FamilySnapshotLookups(
        IReadOnlyDictionary<ElementId, string> phaseNames,
        Func<ElementId, string> elementName,
        Func<WorksetId, string> worksetName) {
        public IReadOnlyDictionary<ElementId, string> PhaseNames { get; } = phaseNames;
        public Func<ElementId, string> ElementName { get; } = elementName;
        public Func<WorksetId, string> WorksetName { get; } = worksetName;
    }
}

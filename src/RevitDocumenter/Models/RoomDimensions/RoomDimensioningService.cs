using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.SimpleServices;

using RevitDocumenter.Models.RoomDimensions.Contours;
using RevitDocumenter.Models.RoomDimensions.Diagnostics;
using RevitDocumenter.Models.RoomDimensions.Geometry;
using RevitDocumenter.Models.RoomDimensions.Layout;
using RevitDocumenter.Models.RoomDimensions.Planning;
using RevitDocumenter.Models.RoomDimensions.Settings;

namespace RevitDocumenter.Models.RoomDimensions;

/// <summary>
/// Запускает образмеривание помещений на активном виде.
/// Шаг 2: удаление своих размеров, контурная модель, привязки, пробные размеры и журнал.
/// </summary>
internal class RoomDimensioningService {
    private const double _wallFaceSlopeTolerance = 1e-6;
    private readonly RevitRepository _revitRepository;
    private readonly ILocalizationService _localizationService;
    private readonly RoomContourBuilder _contourBuilder;
    private readonly ReferenceResolver _referenceResolver;
    private readonly ContourDimensionPlanner _planner;
    private readonly VirtualDimensionBuilder _dimensionBuilder;
    private readonly DebugDumpWriter _dumpWriter;
    private readonly ContourDebugDrawer _contourDrawer;
    private readonly ViewImageExporter _imageExporter;

    public RoomDimensioningService(
        RevitRepository revitRepository,
        ILocalizationService localizationService,
        RoomContourBuilder contourBuilder,
        ReferenceResolver referenceResolver,
        ContourDimensionPlanner planner,
        VirtualDimensionBuilder dimensionBuilder,
        DebugDumpWriter dumpWriter,
        ContourDebugDrawer contourDrawer,
        ViewImageExporter imageExporter) {
        _revitRepository = revitRepository.ThrowIfNull();
        _localizationService = localizationService.ThrowIfNull();
        _contourBuilder = contourBuilder.ThrowIfNull();
        _referenceResolver = referenceResolver.ThrowIfNull();
        _planner = planner.ThrowIfNull();
        _dimensionBuilder = dimensionBuilder.ThrowIfNull();
        _dumpWriter = dumpWriter.ThrowIfNull();
        _contourDrawer = contourDrawer.ThrowIfNull();
        _imageExporter = imageExporter.ThrowIfNull();
    }

    public RoomDimensioningResult Run(RoomDimensioningSettings settings, string settingsPath) {
        settings.ThrowIfNull();
        var result = new RoomDimensioningResult {
            DimensionWindows = settings.Layout.DimensionWindows,
            DimensionDoors = settings.Layout.DimensionDoors,
            AllowDimensionsInOpenings = settings.Layout.AllowDimensionsInOpenings,
            DimensionWallThickness = settings.Layout.DimensionWallThickness,
            SkipOverallForShortChains = settings.Layout.SkipOverallForShortChains,
            ShortChainMaxSegments = settings.Layout.ShortChainMaxSegments,
            IgnoreRoomSeparationLines = settings.Areas.IgnoreRoomSeparationLines,
            IgnoreBeaconPartitions = settings.Areas.IgnoreBeaconPartitions,
            BeaconPartitionText = AreaSettings.NormalizeBeaconPartitionText(settings.Areas.BeaconPartitionText)
        };

        var dimensionTypes = _revitRepository.DimensionTypes
            .GroupBy(t => t.Name)
            .ToDictionary(g => g.Key, g => g.First());
        var pluginTypeNames = new HashSet<string>(settings.RoomTypes.Select(t => t.DimensionTypeName));

        // Значения раскладки: мм на печати * масштаб вида -> мм модели -> футы
        int scale = _revitRepository.ActiveView.Scale;
        double offset = UnitUtilsHelper.ConvertToInternalValue(settings.Layout.FirstTierOffsetPrintMm * scale);
        double maxWitnessLine = UnitUtilsHelper.ConvertToInternalValue(settings.Layout.MaxWitnessLinePrintMm * scale);
        double tierStep = UnitUtilsHelper.ConvertToInternalValue(settings.Layout.TierStepPrintMm * scale);

        var warningSwallower = new WarningSwallower();
        using(var transaction = new Transaction(
                  _revitRepository.Document,
                  _localizationService.GetLocalizedString("RoomDimensioningWindow.Title"))) {
            var failureOptions = transaction.GetFailureHandlingOptions();
            failureOptions.SetFailuresPreprocessor(warningSwallower);
            transaction.SetFailureHandlingOptions(failureOptions);
            transaction.Start();

            result.DeletedDimensionCount = _revitRepository.DeleteDimensionsOfTypes(pluginTypeNames);
            result.DoorObstacles = new DoorObstacleCollector(
                _revitRepository.Document, _revitRepository.ActiveView).Collect();
            result.OpeningFootprints = GetOpeningFootprints();
            var gridLines = GetGridLines();
            var equipmentBounds = GetFamilyBounds(
                BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_SpecialityEquipment);
            if(settings.Debug.Enabled) {
                CollectViewDiagnostics(result);
            }

            foreach(var room in _revitRepository.GetRoomsOnActiveView()) {
                var roomType = RoomTypeMatcher.Match(room, settings);
                if(roomType is null) {
                    result.UnmatchedRoomCount++;
                    continue;
                }

                var contour = _contourBuilder.Build(room, roomType, !settings.Areas.IsEnabled());
                var roomResult = new RoomRunResult(contour);
                result.Rooms.Add(roomResult);
            }
            if(settings.Areas.IsEnabled()) {
                result.Areas.AddRange(new DimensioningAreaBuilder(_revitRepository.Document, _contourBuilder)
                    .Build(result.Rooms, settings.Areas, result.AreaDiagnostics));
            }
            var plans = new List<(RoomRunResult Result, DimensionType Type)>();
            foreach(var roomResult in result.PlanningResults) {
                var contour = roomResult.Contour;
                var roomType = contour.RoomType;
                if(contour.Error != null) {
                    continue;
                }

                _referenceResolver.Resolve(contour);
                if(dimensionTypes.TryGetValue(roomType.DimensionTypeName, out var dimensionType)) {
                    double textSize = DimensionTextHelper.GetTextSize(dimensionType, scale);
                    var options = new PlanningOptions {
                        Offset = offset,
                        TextAllowance = DimensionTextHelper.GetTextAllowance(dimensionType, scale),
                        TextSize = textSize,
                        TextGap = DimensionTextHelper.GetTextGap(dimensionType, scale),
                        TextWidthScale = DimensionTextHelper.GetTextWidthScale(dimensionType),
                        // Плоскости и значения сравниваются с допуском типа помещения, но не точнее 0.5 мм
                        CoordinateTolerance = UnitUtilsHelper.ConvertToInternalValue(
                            Math.Max(0.5, roomType.EqualityToleranceMm)),
                        MergeChains = roomType.MergeChains,
                        MaxWitnessLine = maxWitnessLine,
                        TierStep = tierStep,
                        OverallMinSegments = roomType.OverallDimMinSegments,
                        DuplicateMaxDistance = UnitUtilsHelper.ConvertToInternalValue(
                            Math.Max(0, roomType.DuplicateMaxDistanceMm)),
                        PylonDuplicatesAcrossPylons = roomType.PylonDuplicatesAcrossPylons,
                        IgnoredWallStrips = contour.IgnoredWallStrips,
                        AllowDimensionsInOpenings = settings.Layout.AllowDimensionsInOpenings,
                        Openings = result.OpeningFootprints,
                        GridLines = GetNearbyObstacles(contour, gridLines, l => [l.Start, l.End], textSize),
                        EquipmentBounds = GetNearbyObstacles(
                            contour, equipmentBounds, b => [b.Min, b.Max], textSize),
                        DoorLeaves = GetNearbyObstacles(
                            contour, result.DoorObstacles.Leaves, l => l.Corners, textSize),
                        DoorOpeningArcs = GetNearbyObstacles(
                            contour, result.DoorObstacles.OpeningArcs, a => a.Points, textSize)
                    };
                    roomResult.PlanningOptions = options;
                    roomResult.PlanningLog.Add($"Дверные полотна для текста: {options.DoorLeaves.Count}; "
                                              + $"дуг открывания: {options.DoorOpeningArcs.Count}");
                    roomResult.Dimensions = _planner.Plan(contour, options, roomResult.PlanningLog, countTextIssues: false);
                    plans.Add((roomResult, dimensionType));
                }
            }
            NeighborDimensionAligner.Align(plans.Select(p => p.Result));
            new OpeningReferenceResolver(_revitRepository.Document, _revitRepository.ActiveView)
                .AddDimensions(plans, settings.Layout);
            EquipmentTextRefiner.Refine(plans.Select(p => p.Result));
            NeighborDimensionAligner.AlignWithOpenings(plans.Select(p => p.Result));
            foreach(var (roomResult, _) in plans) {
                TextConflictCounter.RefinePrintSpacing(roomResult);
            }
            NeighborDimensionAligner.RefineIsolatedChains(plans.Select(p => p.Result),
                settings.Layout.SkipOverallForShortChains ? settings.Layout.ShortChainMaxSegments : 0);
            if(settings.Layout.DimensionWallThickness) {
                if(settings.Layout.SkipOverallForShortChains) {
                    // Иначе толщина может включить размер стены, пролёт которого уже покрыт цепочкой проёмов.
                    foreach(var (roomResult, dimensionType) in plans) {
                        OverallDimensionFilter.Apply(roomResult, settings.Layout.ShortChainMaxSegments,
                            dimension => _dimensionBuilder.Create(dimension, dimensionType), openingTotalsOnly: true);
                    }
                }
                AddWallThicknesses(plans);
                NeighborDimensionAligner.RefineRowsNearWallThicknesses(plans.Select(p => p.Result));
            }
            foreach(var (roomResult, dimensionType) in plans) {
                TextConflictCounter.RefineChainEnds(roomResult);
                int countBeforeFilter = roomResult.Dimensions.Count;
                if(settings.Layout.SkipOverallForShortChains) {
                    ChainPairLayoutRefiner.Refine(roomResult, settings.Layout.ShortChainMaxSegments, (first, second) =>
                        _dimensionBuilder.TryCreateChainPair(_revitRepository.Document, first, second, dimensionType));
                    OverallDimensionFilter.Apply(roomResult, settings.Layout.ShortChainMaxSegments,
                        dimension => _dimensionBuilder.Create(dimension, dimensionType));
                }
                SingleDimensionLayoutRefiner.RefineVertical(roomResult, (dimension, originalLength) =>
                    _dimensionBuilder.TryCreateVertical(_revitRepository.Document, dimension, dimensionType,
                        originalLength));
                SingleDimensionLayoutRefiner.Refine(roomResult, (dimension, neighbor) =>
                    _dimensionBuilder.TryCreateShiftedContour(_revitRepository.Document, dimension, dimensionType, neighbor));
                if(roomResult.Dimensions.Count < countBeforeFilter) {
                    TextConflictCounter.RefineChainText(roomResult, (chain, segment, shift) =>
                        VirtualDimensionBuilder.TryShiftChainText(_revitRepository.Document, chain, segment, shift));
                }
            }
            if(settings.Layout.DimensionWallThickness && settings.Layout.SkipOverallForShortChains) {
                TextConflictCounter.RefineWallThicknessLeaders(plans.Select(p => p.Result).ToList(),
                    (dimension, segment, shift) => VirtualDimensionBuilder.TryShiftThicknessLeader(
                        _revitRepository.Document, dimension, segment, shift));
            }
            foreach(var (roomResult, dimensionType) in plans) {
                TextConflictCounter.Count(roomResult.Dimensions, roomResult.PlanningOptions, roomResult.PlanningLog);
                foreach(var dimension in roomResult.Dimensions.Where(d => !d.WallThicknessSegment.HasValue
                    && d.Status is null)) {
                    _dimensionBuilder.Create(dimension, dimensionType);
                }
            }

            transaction.Commit();
        }
        result.Warnings = warningSwallower.Messages;

        // Режим отладки: контур отдельной транзакцией (отменяется одним шагом), изображение вида и журнал
        if(settings.Debug.Enabled) {
            DrawContours(result);
            string folder = GetOutputFolder(settings, settingsPath);
            string baseName = $"roomdims_{DateTime.Now:yyyyMMdd_HHmmss}";
            ExportImage(folder, baseName, result);
            WriteDump(folder, baseName, settingsPath, result);
        }
        return result;
    }

    private void AddWallThicknesses(IReadOnlyList<(RoomRunResult Result, DimensionType Type)> plans) {
        var document = _revitRepository.Document;
        double? cutZ = null;
        if(_revitRepository.ActiveView is ViewPlan plan) {
            var range = plan.GetViewRange();
            if(document.GetElement(range.GetLevelId(PlanViewPlane.CutPlane)) is Level level) {
                cutZ = level.ProjectElevation + range.GetOffset(PlanViewPlane.CutPlane);
            }
        }
        var types = plans.ToDictionary(p => p.Result, p => p.Type);
        WallThicknessPlanner.Place(plans.Select(p => p.Result).ToList(),
            id => GetWallFaces(document, id, cutZ),
            (room, dimension) => _dimensionBuilder.TryCreateWallThickness(document, dimension, types[room]),
            (dimension, delta) => VirtualDimensionBuilder.TryMoveThicknessLeader(document, dimension, 0, delta));
    }

    private static IReadOnlyList<WallThicknessPlanner.WallFace> GetWallFaces(Document document, ElementId id, double? cutZ) {
        if(document.GetElement(id) is not Wall wall || wall.Location is not LocationCurve { Curve: Line }) {
            return [];
        }
        try {
            var bounds = wall.get_BoundingBox(null);
            double? sectionZ = bounds is null
                ? cutZ
                : WallThicknessPlanner.GetSectionElevation(cutZ, bounds.Min.Z, bounds.Max.Z);
            var result = new List<WallThicknessPlanner.WallFace>();
            foreach(var reference in HostObjectUtils.GetSideFaces(wall, ShellLayerType.Interior)
                        .Concat(HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior))) {
                if(wall.GetGeometryObjectFromReference(reference) is not PlanarFace face
                   || Math.Abs(face.FaceNormal.Z) > _wallFaceSlopeTolerance) {
                    continue;
                }
                var origin = new Point2D(face.Origin.X, face.Origin.Y);
                var normal = new Point2D(face.FaceNormal.X, face.FaceNormal.Y).Normalize();
                // Сечение должно проходить по телу стены, а не по проёму между её плоскостями.
                result.Add(new WallThicknessPlanner.WallFace(reference, origin, normal,
                    point => IsOnWallSection(wall, reference, point, sectionZ)));
            }
            return result;
        } catch(Autodesk.Revit.Exceptions.ArgumentException) {
            return [];
        } catch(Autodesk.Revit.Exceptions.InvalidOperationException) {
            return [];
        }
    }

    private static bool IsOnWallSection(Wall wall, Reference reference, Point2D point, double? sectionZ) {
        if(!sectionZ.HasValue) {
            return true;
        }
        try {
            // Геометрия после пробного размера может быть перечитана по той же привязке.
            return wall.GetGeometryObjectFromReference(reference) is PlanarFace face
                   && face.Project(new XYZ(point.X, point.Y, sectionZ.Value)) != null;
        } catch(Autodesk.Revit.Exceptions.ArgumentException) {
            return false;
        } catch(Autodesk.Revit.Exceptions.InvalidOperationException) {
            return false;
        }
    }

    private List<OpeningFootprint> GetOpeningFootprints() {
        var view = _revitRepository.ActiveView;
        using var collector = new FilteredElementCollector(_revitRepository.Document, view.Id);
        using var filter = new ElementMulticategoryFilter(
            new[] { BuiltInCategory.OST_Windows, BuiltInCategory.OST_Doors });
        var result = new List<OpeningFootprint>();
        foreach(var instance in collector.WherePasses(filter).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()) {
            if(instance.IsHidden(view) || instance.Host is not Wall wall) {
                continue;
            }
            // Габарит семейства двери включает распахнутое полотно. Берём только полосу стены.
            bool isWindow = instance.Category.Id == new ElementId(BuiltInCategory.OST_Windows);
            if(!isWindow && instance.Location is LocationPoint location
               && wall.Location is LocationCurve { Curve: Line line }) {
                var axis = new Point2D(line.Direction.X, line.Direction.Y).Normalize();
                var center = new Point2D(location.Point.X, location.Point.Y);
                const BuiltInParameter parameter = BuiltInParameter.DOOR_WIDTH;
                double width = instance.get_Parameter(parameter)?.AsDouble() ?? 0;
                if(width <= 0) {
                    width = instance.Symbol.get_Parameter(parameter)?.AsDouble() ?? 0;
                }
                if(width > 0 && wall.Width > 0) {
                    result.Add(new OpeningFootprint(wall.Id, center, axis, width, wall.Width, false));
                    continue;
                }
            }
            if(instance.get_BoundingBox(view) is { } box) {
                var min = new Point2D(box.Min.X, box.Min.Y);
                var max = new Point2D(box.Max.X, box.Max.Y);
                result.Add(new OpeningFootprint(wall.Id, (min + max) * 0.5, new Point2D(1, 0),
                    max.X - min.X, max.Y - min.Y, isWindow));
            }
        }
        return result;
    }

    private List<(ElementId Id, Point2D Min, Point2D Max)> GetFamilyBounds(params BuiltInCategory[] categories) {
        var view = _revitRepository.ActiveView;
        using var collector = new FilteredElementCollector(_revitRepository.Document, view.Id);
        var bounds = new List<(ElementId Id, Point2D Min, Point2D Max)>();
        var filter = new ElementMulticategoryFilter(categories);
        foreach(var element in collector.WherePasses(filter).OfClass(typeof(FamilyInstance))) {
            // Element.get_BoundingBox возвращает коробку по осям модели.
            var box = element.get_BoundingBox(view);
            if(box is not null) {
                bounds.Add((element.Id, new Point2D(box.Min.X, box.Min.Y), new Point2D(box.Max.X, box.Max.Y)));
            }
        }
        return bounds;
    }

    private List<Segment2D> GetGridLines() {
        var view = _revitRepository.ActiveView;
        using var collector = new FilteredElementCollector(_revitRepository.Document, view.Id);
        return collector.OfClass(typeof(Grid)).Cast<Grid>().Where(grid => !grid.IsHidden(view))
            .SelectMany(grid => GetGridCurves(grid, view))
            .Select(line => {
                var start = line.GetEndPoint(0);
                var end = line.GetEndPoint(1);
                return new Segment2D(new Point2D(start.X, start.Y), new Point2D(end.X, end.Y));
            }).ToList();
    }

    private static IEnumerable<Line> GetGridCurves(Grid grid, View view) {
        try {
            return grid.GetCurvesInView(DatumExtentType.ViewSpecific, view).OfType<Line>();
        } catch(Autodesk.Revit.Exceptions.ArgumentException) {
            return [];
        }
    }

    private static List<T> GetNearbyObstacles<T>(
        RoomContour contour, List<T> obstacles, Func<T, IReadOnlyList<Point2D>> getPoints, double margin) {
        var points = contour.Loops.SelectMany(l => l.Lines)
            .SelectMany(l => new[] { l.Segment.Start, l.Segment.End }).ToList();
        if(points.Count == 0) {
            return [];
        }
        // Габарит препятствия может выходить из соседнего помещения в это.
        double minX = points.Min(p => p.X) - margin;
        double maxX = points.Max(p => p.X) + margin;
        double minY = points.Min(p => p.Y) - margin;
        double maxY = points.Max(p => p.Y) + margin;
        return obstacles.Where(o => {
            var corners = getPoints(o);
            return corners.Min(p => p.X) <= maxX && corners.Max(p => p.X) >= minX
                   && corners.Min(p => p.Y) <= maxY && corners.Max(p => p.Y) >= minY;
        }).ToList();
    }

    private void CollectViewDiagnostics(RoomDimensioningResult result) {
        try {
            // Снимок до создания новых размеров и цветной отладки, чтобы не записывать их как препятствия.
            result.ViewDiagnostics = new ViewObstacleCollector(
                _revitRepository.Document, _revitRepository.ActiveView, result.DoorObstacles.Geometry).Collect();
        } catch(Exception ex) {
            result.ViewDiagnosticsError = $"{ex.GetType().Name}: {ex.Message}";
        }
    }

    private void DrawContours(RoomDimensioningResult result) {
        var warningSwallower = new WarningSwallower();
        using var transaction = new Transaction(
            _revitRepository.Document,
            _localizationService.GetLocalizedString("RoomDimensioningWindow.DebugContourTransaction"));
        var failureOptions = transaction.GetFailureHandlingOptions();
        failureOptions.SetFailuresPreprocessor(warningSwallower);
        transaction.SetFailureHandlingOptions(failureOptions);
        transaction.Start();

        result.DebugLineCount = _contourDrawer.Draw(
            result.PlanningResults.Where(r => r.Contour.Error == null).Select(r => r.Contour));

        transaction.Commit();
        result.Warnings.AddRange(warningSwallower.Messages);
    }

    private static string GetOutputFolder(RoomDimensioningSettings settings, string settingsPath) {
        // Без папки пишем рядом с файлом настроек
        return string.IsNullOrWhiteSpace(settings.Debug.OutputFolder)
            ? Path.GetDirectoryName(settingsPath)
            : settings.Debug.OutputFolder;
    }

    private void ExportImage(string folder, string baseName, RoomDimensioningResult result) {
        try {
            result.ImagePath = _imageExporter.Export(folder, baseName);
        } catch(Exception ex) {
            result.ImageError = $"{ex.GetType().Name}: {ex.Message}";
        }
    }

    private void WriteDump(string folder, string baseName, string settingsPath, RoomDimensioningResult result) {
        try {
            result.DumpPath = _dumpWriter.Write(folder, baseName, settingsPath, result);
        } catch(Exception ex) {
            result.DumpError = $"{ex.GetType().Name}: {ex.Message}";
        }
    }
}

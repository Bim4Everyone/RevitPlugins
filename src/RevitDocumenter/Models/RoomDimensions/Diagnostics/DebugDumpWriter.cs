using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

using Autodesk.Revit.DB;

using pyRevitLabs.Json;

using RevitDocumenter.Models.RoomDimensions.Contours;
using RevitDocumenter.Models.RoomDimensions.Geometry;

namespace RevitDocumenter.Models.RoomDimensions.Diagnostics;

/// <summary>
/// Пишет подробный журнал запуска в JSON для разбора результатов.
/// </summary>
internal class DebugDumpWriter {
    private readonly RevitRepository _revitRepository;

    public DebugDumpWriter(RevitRepository revitRepository) {
        _revitRepository = revitRepository.ThrowIfNull();
    }

    /// <returns>Путь к записанному файлу.</returns>
    public string Write(string outputFolder, string baseName, string settingsPath, RoomDimensioningResult result) {
        Directory.CreateDirectory(outputFolder);
        string path = Path.Combine(outputFolder, baseName + ".json");

        var view = _revitRepository.ActiveView;
        var dump = new {
            RunAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            RevitVersion = _revitRepository.Application.VersionNumber,
            Build = GetBuildIdentity(),
            Document = _revitRepository.Document.Title,
            View = view.Name,
            ViewScale = view.Scale,
            SettingsPath = settingsPath,
            result.ImagePath,
            result.ImageError,
            Summary = new {
                Rooms = result.Rooms.Count,
                result.UnmatchedRoomCount,
                result.RoomErrorCount,
                Areas = result.Areas.Count,
                result.AreaErrorCount,
                Lines = result.LineCount,
                LinesWithoutReference = result.LinesWithoutReferenceCount,
                Dimensions = result.DimensionCount,
                DimensionsOk = result.DimensionOkCount,
                DimensionsByStatus = result.PlanningResults
                    .SelectMany(r => r.Dimensions)
                    .GroupBy(d => d.Status ?? "NotCreated")
                    .ToDictionary(g => g.Key, g => g.Count()),
                TextIssues = result.PlanningResults
                    .SelectMany(r => r.Dimensions)
                    .SelectMany(d => d.TextIssues)
                    .GroupBy(k => k)
                    .ToDictionary(g => g.Key, g => g.Count()),
                DeletedDimensions = result.DeletedDimensionCount
            },
            RevitWarnings = result.Warnings,
            result.ViewDiagnostics,
            result.ViewDiagnosticsError,
            DoorObstacles = new {
                result.DoorObstacles.DoorCount,
                Leaves = result.DoorObstacles.Leaves.Select(l => new {
                    l.DoorId,
                    CornersMm = l.Corners.Select(Mm).ToList()
                }).ToList(),
                OpeningArcs = result.DoorObstacles.OpeningArcs.Select(a => new {
                    a.DoorId,
                    a.IsWindow,
                    PointsMm = a.Points.Select(Mm).ToList()
                }).ToList(),
                result.DoorObstacles.WithoutRecognizedLeaf,
                result.DoorObstacles.Errors
            },
            OpeningFootprints = result.OpeningFootprints.Select(o => new {
                WallId = IdValue(o.WallId),
                CenterFeet = new[] { o.Center.X, o.Center.Y },
                Axis = new[] { o.Axis.X, o.Axis.Y },
                WidthFeet = o.Width,
                DepthFeet = o.Depth,
                o.IsWindow
            }).ToArray(),
            AreaSettings = new {
                result.IgnoreRoomSeparationLines,
                result.IgnoreBeaconPartitions,
                result.BeaconPartitionText
            },
            OpeningSettings = new {
                result.DimensionWindows,
                result.DimensionDoors,
                result.AllowDimensionsInOpenings
            },
            WallThicknessSettings = new { result.DimensionWallThickness },
            OverallDimensionSettings = new { result.SkipOverallForShortChains, result.ShortChainMaxSegments },
            result.AreaDiagnostics,
            Rooms = result.Rooms.Select(DumpRoom).ToList(),
            Areas = result.Areas.Select(DumpRoom).ToList()
        };

        string json = JsonConvert.SerializeObject(dump, Formatting.Indented);
        File.WriteAllText(path, json, new UTF8Encoding(false));
        return path;
    }

    private static object GetBuildIdentity() {
        var module = typeof(DebugDumpWriter).Module;
        var assembly = module.Assembly;
        var metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToList();
        string GetValue(string key) => metadata.FirstOrDefault(a => a.Key == key)?.Value;
        return new {
            Mvid = module.ModuleVersionId,
            AssemblyVersion = assembly.GetName().Version?.ToString(),
            Commit = GetValue("RevitPluginsCommit"),
            IsDirty = bool.TryParse(GetValue("RevitPluginsDirty"), out bool dirty) ? (bool?) dirty : null
        };
    }

    private object DumpRoom(RoomRunResult roomResult) {
        var contour = roomResult.Contour;
        return new {
            RoomId = contour.Room is null ? (long?) null : IdValue(contour.Room.Id),
            Number = contour.Room?.Number,
            Name = contour.Room?.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString(),
            MemberRoomIds = roomResult.MemberContours.Select(c => IdValue(c.Room.Id)).ToList(),
            MemberRoomNumbers = roomResult.MemberContours.Select(c => c.Room.Number).ToList(),
            IgnoredSourceIds = roomResult.MemberContours.SelectMany(c => c.Loops)
                .SelectMany(l => l.Lines).Select(l => l.SourceId)
                .Where(id => id != null && contour.IgnoredSourceIds.Contains(id))
                .Distinct().Select(IdValue).OrderBy(id => id).ToList(),
            RoomType = contour.RoomType.Name,
            contour.BoundaryLocation,
            contour.Error,
            TextMetrics = roomResult.PlanningOptions is null ? null : new {
                SizeMm = Math.Round(UnitUtilsHelper.ConvertFromInternalValue(roomResult.PlanningOptions.TextSize), 3),
                GapMm = Math.Round(UnitUtilsHelper.ConvertFromInternalValue(roomResult.PlanningOptions.TextGap), 3),
                WidthScale = roomResult.PlanningOptions.TextWidthScale,
                DoorLeaves = roomResult.PlanningOptions.DoorLeaves.Count,
                DoorOpeningArcs = roomResult.PlanningOptions.DoorOpeningArcs.Count,
                DoorTextClearanceMm = Math.Round(
                    UnitUtilsHelper.ConvertFromInternalValue(roomResult.PlanningOptions.DoorTextClearance), 3)
            },
            Loops = contour.Loops.Select(loop => new {
                loop.Index,
                loop.IsOuter,
                AreaM2 = Math.Round(Math.Abs(loop.SignedArea) * 0.09290304, 3),
                Orientation = loop.SignedArea > 0 ? "CCW" : "CW",
                loop.RawLineCount,
                loop.NormalizationLog,
                Elements = loop.Elements.Select(DumpElement).ToList()
            }).ToList(),
            roomResult.PlanningLog,
            Dimensions = roomResult.Dimensions.Select(d => new {
                d.Id,
                d.Kind,
                d.WallThicknessSegment,
                WallThicknessText = d.WallThicknessSegment is int thickness
                                    && d.TextOffsets.TryGetValue(thickness, out var offset) ? new {
                    offset.Mode,
                    Leader = d.ActualWallThicknessHasLeader,
                    BentLeader = offset.Leader,
                    AlongMm = Math.Round(UnitUtilsHelper.ConvertFromInternalValue(offset.Along), 1),
                    AcrossMm = Math.Round(UnitUtilsHelper.ConvertFromInternalValue(offset.Across), 1),
                    TextPositionMm = d.ActualWallThicknessTextPosition is Point2D text ? Mm(text) : null,
                    LeaderEndMm = d.ActualWallThicknessLeaderEnd is Point2D end ? Mm(end) : null
                } : null,
                d.InvolvesInner,
                DirectionDeg = Math.Round(Math.Atan2(d.Direction.Y, d.Direction.X) * 180 / Math.PI, 3),
                SideSign = d.SideSign,
                LinePositionMm = Math.Round(UnitUtilsHelper.ConvertFromInternalValue(d.LinePosition), 1),
                ContourPositionMm = Math.Round(UnitUtilsHelper.ConvertFromInternalValue(d.ContourPosition), 1),
                MaxWitnessLineMm = Math.Round(UnitUtilsHelper.ConvertFromInternalValue(d.MaxWitnessLength), 1),
                d.Sources,
                d.TextIssues,
                Anchors = d.Anchors.Select(a => new {
                    CoordinateMm = Math.Round(UnitUtilsHelper.ConvertFromInternalValue(a.Coordinate), 1),
                    Element = $"{a.LoopIndex}:{a.ElementIndex}"
                }).ToList(),
                ExpectedSegmentsMm = d.ExpectedSegments
                    .Select(v => Math.Round(UnitUtilsHelper.ConvertFromInternalValue(v), 1))
                    .ToList(),
                ActualSegmentsMm = d.ActualSegmentsMm
                    .Select(v => v.HasValue ? Math.Round(v.Value, 1) : (double?) null)
                    .ToList(),
                DimensionId = d.DimensionId is null ? (long?) null : IdValue(d.DimensionId),
                ActualLayout = DumpActualLayout(d.DimensionId),
                d.Status,
                d.Error
            }).ToList()
        };
    }

    // Журнал пишется после фиксации транзакции и регенерации. Берём геометрию из модели,
    // сохраняя исходный знак направления Revit и порядок его сегментов.
    private object DumpActualLayout(ElementId id) {
        if(id is null) {
            return null;
        }
        try {
            if(_revitRepository.Document.GetElement(id) is not Dimension dimension) {
                return new { Error = "Размер отсутствует в документе" };
            }
            using var curve = dimension.Curve;
            if(curve is not Line line) {
                return new { Error = "Размерная линия не является прямой" };
            }
            var view = _revitRepository.ActiveView;
            var right = view.RightDirection;
            var up = view.UpDirection;
            var direction = line.Direction;
            var segments = new List<object>();
            if(dimension.NumberOfSegments <= 1) {
                segments.Add(DumpText(0, null));
            } else {
                var parts = dimension.Segments;
                for(int i = 0; i < parts.Size; i++) {
                    segments.Add(DumpText(i, parts.get_Item(i)));
                }
            }
            return new {
                dimension.HasLeader,
                Direction = new[] { direction.X, direction.Y, direction.Z },
                DirectionDeg = Math.Atan2(direction.Y, direction.X) * 180 / Math.PI,
                ViewDirectionDeg = Math.Atan2(direction.DotProduct(up), direction.DotProduct(right)) * 180 / Math.PI,
                Segments = segments
            };

            object DumpText(int index, DimensionSegment segment) {
                try {
                    var origin = segment is null ? dimension.Origin : segment.Origin;
                    var text = segment is null ? dimension.TextPosition : segment.TextPosition;
                    if(origin is null || text is null) {
                        return new { Index = index, Error = "Центр сегмента или позиция текста недоступны" };
                    }
                    var delta = text - origin;
                    return new {
                        Index = index,
                        OriginMm = Coordinates(origin),
                        TextPositionMm = Coordinates(text),
                        RightMm = UnitUtilsHelper.ConvertFromInternalValue(delta.DotProduct(right)),
                        UpMm = UnitUtilsHelper.ConvertFromInternalValue(delta.DotProduct(up))
                    };
                } catch(Exception ex) {
                    return new { Index = index, Error = $"{ex.GetType().Name}: {ex.Message}" };
                }
            }
        } catch(Exception ex) {
            return new { Error = $"{ex.GetType().Name}: {ex.Message}" };
        }

        static double[] Coordinates(XYZ point) {
            return [
                UnitUtilsHelper.ConvertFromInternalValue(point.X),
                UnitUtilsHelper.ConvertFromInternalValue(point.Y),
                UnitUtilsHelper.ConvertFromInternalValue(point.Z)
            ];
        }
    }

    private object DumpElement(ContourElement element) {
        return element switch {
            ContourLine line => (object) new {
                Kind = line.IsArc ? "Arc" : "Line",
                line.Index,
                line.RawIndices,
                line.IsFiltered,
                StartMm = Mm(line.Segment.Start),
                EndMm = Mm(line.Segment.End),
                // Для воспроизведения топологии не теряем микрозазоры округлением до 0,1 мм.
                StartMmExact = new[] {
                    UnitUtilsHelper.ConvertFromInternalValue(line.Segment.Start.X),
                    UnitUtilsHelper.ConvertFromInternalValue(line.Segment.Start.Y)
                },
                EndMmExact = new[] {
                    UnitUtilsHelper.ConvertFromInternalValue(line.Segment.End.X),
                    UnitUtilsHelper.ConvertFromInternalValue(line.Segment.End.Y)
                },
                LengthMm = Math.Round(UnitUtilsHelper.ConvertFromInternalValue(line.Segment.Length), 1),
                DirectionDeg = Math.Round(Math.Atan2(line.Segment.Direction.Y, line.Segment.Direction.X) * 180 / Math.PI, 3),
                InwardNormal = new[] { Math.Round(line.InwardNormal.X, 4), Math.Round(line.InwardNormal.Y, 4) },
                Source = DumpSource(line),
                InferredSourceId = line.InferredSourceId is null ? (long?) null : IdValue(line.InferredSourceId),
                Reference = DumpReference(line)
            },
            ContourPoint point => (object) new {
                Kind = "ContourPoint",
                point.Index,
                AtMm = Mm(point.Location),
                AngleDeg = Math.Round(point.AngleDeg, 3),
                Reference = DumpReference(point)
            },
            _ => null
        };
    }

    private object DumpSource(ContourLine line) {
        if(line.SourceId is null || line.SourceId == ElementId.InvalidElementId) {
            return null;
        }
        var element = _revitRepository.Document.GetElement(line.SourceId);
        bool isLink = line.LinkSourceId != null && line.LinkSourceId != ElementId.InvalidElementId;
        return new {
            Id = IdValue(line.SourceId),
            LinkElementId = isLink ? IdValue(line.LinkSourceId) : (long?) null,
            Class = element?.GetType().Name,
            Category = element?.Category?.Name,
            TypeName = element is null
                ? null
                : _revitRepository.Document.GetElement(element.GetTypeId())?.Name
        };
    }

    private object DumpReference(ContourElement element) {
        string stable = null;
        if(element.Reference != null) {
            try {
                stable = element.Reference.ConvertToStableRepresentation(_revitRepository.Document);
            } catch(Exception ex) {
                stable = $"<{ex.GetType().Name}>";
            }
        }
        return new {
            Found = element.Reference != null,
            Method = element.ReferenceMethod,
            Stable = stable,
            Error = element.ReferenceError
        };
    }

    private static double[] Mm(Point2D point) {
        return [
            Math.Round(UnitUtilsHelper.ConvertFromInternalValue(point.X), 1),
            Math.Round(UnitUtilsHelper.ConvertFromInternalValue(point.Y), 1)
        ];
    }

    private static long IdValue(ElementId id) {
#if REVIT_2024_OR_GREATER
        return id.Value;
#else
        return id.IntegerValue;
#endif
    }
}

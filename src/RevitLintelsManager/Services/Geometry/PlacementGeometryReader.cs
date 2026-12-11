using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Revit;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Struct;

using static RevitLintelsManager.Services.Revit.RevitElementRead;
using static RevitLintelsManager.Services.Geometry.RevitGeometry;

namespace RevitLintelsManager.Services.Geometry;

/// <summary>Определяет фактический вырез проёма и плоскости привязки перемычки.</summary>
internal sealed class PlacementGeometryReader : IPlacementGeometryReader {
    /// <summary>Возвращает привязку экземпляра, если три центральные плоскости задают начало семейства.</summary>
    public GeometryFacts ReadLintelGeometry(IGeometryReadContext geometry, FamilyInstance instance) {
        var placement = ReadOptional(() => GetPlacement(instance));
        var frame = geometry.GetWallFrame(ReadOptional(() => instance.Host as Wall));
        var anchor = placement is null
            ? null
            : ReadOptional(() => ReadAnchor(geometry, instance, placement));
        return new GeometryFacts(
            placement,
            frame,
            null,
            anchor,
            anchor is null
                ? "Geometry.Limitation.LintelReferencePlanesUnavailable"
                : null);
    }

    /// <inheritdoc />
    public (Wall Wall, GeometryFacts Geometry) ReadAdjacentOpeningGeometry(
        IGeometryReadContext geometry,
        FamilyInstance instance,
        (double? WidthMm, double? HeadHeightMm) dimensions,
        IEnumerable<Wall> candidates) {
        var host = ReadOptional(() => instance.Host as Wall);
        var opening = new OpeningCutInput(geometry, instance, dimensions);
        var hostFacts = ReadOpeningGeometry(opening);
        var hostFaces = host is null
            ? null
            : ReadOptional(() => geometry.GetRevealFaces(host));
        if(hostFaces is null) {
            return (host, hostFacts);
        }

        var walls = new List<Wall>();
        WallFrame frame = null;
        bool cutsHost = hostFaces[instance.Id]
            .Any();
        if(cutsHost) {
            walls.Add(host);
            frame = hostFacts.Wall;
            if(frame is null) {
                return (host, hostFacts);
            }
        }

        foreach(var wall in candidates
                    .Where(w => w.Id != host.Id)) {
            var other = geometry.GetWallFrame(wall);
            if(other is null
               || (cutsHost && !SharesCutAxis(frame, other))) {
                continue;
            }

            if(ReadOptional(() => geometry.GetRevealFaces(wall)?[instance.Id]
                   .Any())
               != true) {
                continue;
            }

            if(frame is not null
               && !SharesCutAxis(frame, other)) {
                return (host, hostFacts);
            }

            frame ??= other;
            walls.Add(wall);
        }

        if(walls.Count == 0
           || (walls.Count == 1 && walls[0].Id == host.Id)) {
            return (host, hostFacts);
        }

        var primary = walls[0];
        if(walls.Count == 1) {
            var cut = ReadOptional(() => ReadCut(opening, (primary, frame)));
            if(cut is not null) {
                return (primary, new GeometryFacts(hostFacts.Placement, frame, cut, null, null));
            }

            var top = ReadOptional(() => ReadOpenTop(opening, (primary, frame)));
            return top.HasValue
                ? (primary, new GeometryFacts(hostFacts.Placement, frame, "Geometry.Limitation.OpenCutTop", top))
                : (host, hostFacts);
        }

        var combined = ReadOptional(() => ReadCombinedOpening(opening, walls, frame, hostFacts.Placement));
        return (primary, combined
                         ?? new GeometryFacts(
                             hostFacts.Placement,
                             frame,
                             null,
                             null,
                             "Geometry.Limitation.DiscontinuousMultiWallCut") {
                             LowestSillElevation =
                                 ReadOptional(() => ReadLowestSillElevation(geometry, instance, walls))
                         });
    }

    // Читает контур выреза и сверяет неполные границы с параметрами.
    private GeometryFacts ReadOpeningGeometry(OpeningCutInput opening) {
        var geometry = opening.Geometry;
        var instance = opening.Instance;
        var placement = ReadOptional(() => GetPlacement(instance));
        var wall = ReadOptional(() => instance.Host as Wall);
        var frame = geometry.GetWallFrame(wall);
        if(frame is null) {
            return new GeometryFacts(placement, null, null, null, "Geometry.Limitation.WallSidePlanesUnavailable");
        }

        var cut = ReadOptional(() => ReadCut(opening, (wall, frame)));
        if(cut is not null) {
            return new GeometryFacts(placement, frame, cut, null, null);
        }

        var openTop = ReadOptional(() => ReadOpenTop(opening, (wall, frame)));
        var searchTop = openTop.HasValue
            ? null
            : ReadOptional(() => ReadSearchTop(opening, (wall, frame)));
        bool hasConflictingCut = !openTop.HasValue
                                 && ReadOptional(() => HasConflictingCut(geometry, instance, wall, frame));
        return new GeometryFacts(
            placement,
            frame,
            "Geometry.Limitation.ClosedHostCutUnavailable",
            openTop,
            searchTop?.Center,
            hasConflictingCut) {
            CutClippedAtWallEnd = searchTop?.ClippedAtWallEnd == true,
            LowestSillElevation = openTop.HasValue || searchTop.HasValue
                ? null
                : ReadOptional(() => ReadLowestSillElevation(geometry, instance, [wall]))
        };
    }

    // Плоская нижняя грань задаёт отметку даже при разрыве её контура соседним вырезом.
    private static double? ReadLowestSillElevation(
        IGeometryReadContext geometry,
        FamilyInstance opening,
        IEnumerable<Wall> walls) {
        return walls
            .SelectMany(wall => geometry.GetRevealFaces(wall)?[opening.Id] ?? [])
            .OfType<PlanarFace>()
            .Where(face => face.FaceNormal.Z > 0
                           && face.FaceNormal.CrossProduct(XYZ.BasisZ).GetLength()
                           <= PluginConfig.SystemPluginConfig.DirectionEpsilon)
            .Min(face => (double?) face.Origin.Z);
    }

    // Отделяет соседний слой стены от продолжения кладки вдоль её оси.
    private static bool SharesCutAxis(WallFrame frame, WallFrame other) {
        return AsXyz(frame.Along).CrossProduct(AsXyz(other.Along)).GetLength() <= PluginConfig.SystemPluginConfig.DirectionEpsilon
               && Math.Abs(frame.ToLocal(other.Origin).Y)
               < Math.Min(frame.Thickness, other.Thickness) / 2 - _lengthEpsilon;
    }

    // Проецирует фрагменты в одну систему координат, включая стены с обратным направлением оси.
    private GeometryFacts ReadCombinedOpening(
        OpeningCutInput opening,
        List<Wall> walls,
        WallFrame frame,
        AlignmentPlanes placement) {
        var geometry = opening.Geometry;
        var instance = opening.Instance;
        var parts = new List<Reveal>();
        foreach(var wall in walls) {
            var other = geometry.GetWallFrame(wall);
            var origin = frame.ToWorld(0, frame.ToLocal(other.Origin).Y, 0);
            var local = new WallFrame(origin, frame.Along.X, frame.Along.Y, other.Thickness);
            foreach(var face in geometry.GetRevealFaces(wall)[instance.Id]) {
                var reveal = ReadReveal(face, local, AsXyz(frame.Along));
                if(reveal is null) {
                    return null;
                }

                parts.Add(reveal);
            }
        }

        var reveals = parts
            .GroupBy(r => r.Side)
            .Select(MergeReveals)
            .ToList();
        if(reveals
           .Any(r => r is null)) {
            return null;
        }

        var cut = ReadCut(opening, (walls[0], frame), (reveals, walls));
        var openTop = cut is null
            ? ReadOpenTop(opening, (walls[0], frame), (reveals, walls))
            : null;
        if(cut is null
           && !openTop.HasValue) {
            return null;
        }

        var facts = cut is null
            ? new GeometryFacts(placement, frame, "Geometry.Limitation.OpenMultiWallCutTop", openTop)
            : new GeometryFacts(placement, frame, cut, null, null);
        facts.AdditionalCutWallIds = walls
            .Skip(1)
            .Select(w => w.UniqueId)
            .ToArray();
        return facts;
    }

    // Собирает одну сторону контура только из лежащих на одной прямой непрерывных участков.
    private static Reveal MergeReveals(IGrouping<RevealSide, Reveal> parts) {
        bool horizontal = parts.Key is RevealSide.Head or RevealSide.Sill;
        var first = parts
            .First();
        double end = horizontal
            ? parts
                .Min(r => r.XMin)
            : parts
                .Min(r => r.ZMin);
        foreach(var part in parts
                    .OrderBy(r => horizontal
                        ? r.XMin
                        : r.ZMin)) {
            if(!Near(
                   horizontal
                       ? part.ZMin
                       : part.XMin,
                   horizontal
                       ? first.ZMin
                       : first.XMin)
               || (horizontal
                   ? part.XMin
                   : part.ZMin)
               > end + _lengthEpsilon) {
                return null;
            }

            end = Math.Max(
                end,
                horizontal
                    ? part.XMax
                    : part.ZMax);
        }

        return new Reveal(
            parts.Key,
            parts
                .Min(r => r.XMin),
            parts
                .Max(r => r.XMax),
            parts
                .Min(r => r.ZMin),
            parts
                .Max(r => r.ZMax));
    }

    // Проверяет разрыв или укорочение горизонтальной грани по откосам другого выреза этой стены.
    private static bool HasConflictingCut(
        IGeometryReadContext geometry,
        FamilyInstance instance,
        Wall wall,
        WallFrame frame) {
        var faces = geometry.GetRevealFaces(wall);
        if(faces is null) {
            return false;
        }

        var along = AsXyz(frame.Along);
        var sections = HorizontalSections(faces[instance.Id]);
        if(sections.Count == 0) {
            return false;
        }

        var extent = ReadSectionExtent(instance, frame, sections);
        foreach(var entry in faces
                    .Where(entry => entry.Key != instance.Id)) {
            var other = geometry.Document.GetElement(entry.Key);
            if(other is not Opening
               && (other is not FamilyInstance insert
                   || insert.Category?.GetBuiltInCategory() is not
                       (BuiltInCategory.OST_Doors or BuiltInCategory.OST_Windows))) {
                continue;
            }

            if(extent.HasValue
               && other is FamilyInstance neighbor
               && ReadSectionExtent(neighbor, frame, HorizontalSections(entry)) is { } otherExtent) {
                var own = extent.Value;
                double overlapX = Math.Min(own.Right, otherExtent.Right) - Math.Max(own.Left, otherExtent.Left);
                double overlapZ = Math.Min(own.Top, otherExtent.Top) - Math.Max(own.Bottom, otherExtent.Bottom);
                if(overlapX >= -_lengthEpsilon
                   && overlapZ >= -_lengthEpsilon
                   && Math.Max(overlapX, overlapZ) > _lengthEpsilon) {
                    return true;
                }
            }

            var jambs = entry
                .Select(face => ReadReveal(face, frame, along))
                .OfType<Reveal>()
                .ToList();
            if(jambs
               .Where(jamb => jamb.Side == RevealSide.Left)
               .Any(left =>
                   jambs
                       .Where(jamb => jamb.Side == RevealSide.Right && jamb.XMax > left.XMin + _lengthEpsilon)
                       .Any(right => BreaksReveal(sections, left, right, RevealSide.Head)
                                     || BreaksReveal(sections, left, right, RevealSide.Sill)
                                     || TrimsReveal(sections, left, right)))) {
                return true;
            }
        }

        return false;

        List<Reveal> HorizontalSections(IEnumerable<Face> source) =>
            source
                .OfType<PlanarFace>()
                .Where(face =>
                    face.FaceNormal.CrossProduct(XYZ.BasisZ).GetLength() <= PluginConfig.SystemPluginConfig.DirectionEpsilon)
                .SelectMany(face => face.EdgeLoops
                    .Cast<EdgeArray>()
                    .Select(edges => ReadReveal(face, edges, frame, along)))
                .OfType<Reveal>()
                .ToList();
    }

    // Ограничивает ширину фактическими кромками, лежащими на отметках верха и низа экземпляра.
    private static (double Left, double Right, double Bottom, double Top)? ReadSectionExtent(
        FamilyInstance instance,
        WallFrame frame,
        IReadOnlyList<Reveal> sections) {
        if(sections.Count == 0
           || instance.Document.GetElement(instance.LevelId) is not Level level
           || !instance.IsExistsParam(BuiltInParameter.INSTANCE_HEAD_HEIGHT_PARAM)
           || !instance.IsExistsParam(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM)
           || instance.GetParam(BuiltInParameter.INSTANCE_HEAD_HEIGHT_PARAM) is not { HasValue: true } head
           || instance.GetParam(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM) is not { HasValue: true } sill) {
            return null;
        }

        double offset = level.ProjectElevation - frame.Origin.Z;
        double bottom = offset + sill.AsDouble();
        double top = offset + head.AsDouble();
        var edges = sections
            .Where(s => Near(
                s.ZMin,
                s.Side == RevealSide.Head
                    ? top
                    : bottom))
            .ToList();
        return top > bottom && edges.Count > 0
            ? (
                edges
                    .Min(s => s.XMin),
                edges
                    .Max(s => s.XMax),
                bottom,
                top)
            : null;
    }

    // Связывает кромки двух фрагментов грани с началом или концом соседних откосов.
    private static bool BreaksReveal(IReadOnlyList<Reveal> sections, Reveal left, Reveal right, RevealSide side) {
        double height = side == RevealSide.Head
            ? left.ZMin
            : left.ZMax;
        double rightHeight = side == RevealSide.Head
            ? right.ZMin
            : right.ZMax;
        return Near(height, rightHeight)
               && sections
                   .Any(section => section.Side == side
                                   && Near(section.ZMax, height)
                                   && Near(section.XMax, left.XMin))
               && sections
                   .Any(section => section.Side == side
                                   && Near(section.ZMax, height)
                                   && Near(section.XMin, right.XMax));
    }

    // Подтверждает укороченную грань по полной противоположной грани и двум откосам соседнего выреза.
    private static bool TrimsReveal(IReadOnlyList<Reveal> sections, Reveal left, Reveal right) {
        foreach(var section in sections) {
            double height = section.ZMax;
            bool isHead = section.Side == RevealSide.Head;
            double leftContact = isHead
                ? left.ZMin
                : left.ZMax;
            double rightContact = isHead
                ? right.ZMin
                : right.ZMax;
            bool touchesLeft = Near(section.XMax, left.XMin)
                               && Near(leftContact, height)
                               && CoversHeight(right, height);
            bool touchesRight = Near(section.XMin, right.XMax)
                                && Near(rightContact, height)
                                && CoversHeight(left, height);
            if((touchesLeft
                || touchesRight)
               && sections
                   .Any(other => other.Side != section.Side
                                 && (isHead
                                     ? other.ZMax < height - _lengthEpsilon
                                     : other.ZMax > height + _lengthEpsilon)
                                 && ((touchesLeft
                                      && Near(other.XMin, section.XMin)
                                      && Near(other.XMax, right.XMax))
                                     || (touchesRight
                                         && Near(other.XMin, left.XMin)
                                         && Near(other.XMax, section.XMax))))) {
                return true;
            }
        }

        return false;
    }

    // Проверяет, что откос соседнего выреза существует на отметке укороченной грани.
    private static bool CoversHeight(Reveal jamb, double height) {
        return jamb.ZMin <= height + _lengthEpsilon && jamb.ZMax >= height - _lengthEpsilon;
    }

    // Локализует верх для исключения далёких кандидатов при неполном контуре выреза.
    private (GeometryPoint Center, bool ClippedAtWallEnd)? ReadSearchTop(
        OpeningCutInput opening,
        (Wall Element, WallFrame Frame) cutWall) {
        var geometry = opening.Geometry;
        var instance = opening.Instance;
        (var widthMm, var headHeightMm) = opening.Dimensions;
        (var wall, var frame) = cutWall;
        if(!widthMm.HasValue
           || !headHeightMm.HasValue
           || geometry.Document.GetElement(instance.LevelId) is not Level level) {
            return null;
        }

        var faces = geometry.GetRevealFaces(wall)?[instance.Id]
            .ToList();
        if(faces is null
           || faces.Count == 0) {
            return null;
        }

        var along = AsXyz(frame.Along);
        double top = level.ProjectElevation
                     - frame.Origin.Z
                     + UnitUtils.ConvertToInternalUnits(headHeightMm.Value, UnitTypeId.Millimeters);
        var reveals = faces
            .Select(face => ReadReveal(face, frame, along))
            .Where(reveal => reveal is not null)
            .ToList();
        var heads = reveals
            .Where(reveal => reveal.Side == RevealSide.Head)
            .ToList();
        if(heads.Count > 0) {
            var head = heads[0];
            if(heads.Count != 1
               || !Near(head.ZMax, top)) {
                return null;
            }

            if(MatchesLength(widthMm, head.XMax - head.XMin) == true) {
                return (frame.ToWorld((head.XMin + head.XMax) / 2, 0, head.ZMax), false);
            }

            var unclippedCenter = reveals.Count == faces.Count
                ? ReadClippedSearchTop(opening, cutWall, widthMm.Value, (head, reveals))
                : null;
            return unclippedCenter.HasValue
                ? (unclippedCenter.Value, true)
                : null;
        }

        var sills = reveals
            .Where(reveal => reveal.Side == RevealSide.Sill)
            .ToList();
        if(sills.Count != 1) {
            return null;
        }

        var sill = sills[0];
        if(top <= sill.ZMax + _lengthEpsilon
           || MatchesLength(widthMm, sill.XMax - sill.XMin) != true
           || !faces
               .Any(face => HasJambTop(face, frame, along, (sill, top)))) {
            return null;
        }

        double x = (sill.XMin + sill.XMax) / 2;
        double middle = (sill.ZMax + top) / 2;
        var back = AsXyz(frame.ToWorld(x, -frame.Thickness / 2, middle));
        var front = AsXyz(frame.ToWorld(x, frame.Thickness / 2, middle));
        return geometry.Intersect(wall, back, front)?.Count == 0
            ? (frame.ToWorld(x, 0, top), false)
            : null;
    }

    // У выреза, обрезанного торцом стены, для поиска замка используем проверенную центральную плоскость проёма.
    private static GeometryPoint? ReadClippedSearchTop(
        OpeningCutInput opening,
        (Wall Element, WallFrame Frame) cutWall,
        double widthMm,
        (Reveal Head, IReadOnlyList<Reveal> All) contour) {
        var geometry = opening.Geometry;
        var instance = opening.Instance;
        (var wall, var frame) = cutWall;
        var head = contour.Head;
        var jambs = contour.All
            .Where(reveal => reveal.Side is RevealSide.Left or RevealSide.Right)
            .ToList();
        if(jambs.Count != 1
           || geometry.GetWidthPlane(instance) is not { } widthPlane) {
            return null;
        }

        var jamb = jambs[0];
        bool missingLeft = jamb.Side == RevealSide.Right;
        double jambEdge = missingLeft
            ? head.XMax
            : head.XMin;
        double wallEnd = missingLeft
            ? head.XMin
            : head.XMax;
        if(!MatchesJamb(jamb, jambEdge, jamb.ZMin, head.ZMax)
           || !ReachesWallEnd([wall], frame, head, missingLeft)) {
            return null;
        }

        using var pose = instance.GetTransform();
        if(pose.BasisX.Normalize().CrossProduct(AsXyz(frame.Along)).GetLength() > PluginConfig.SystemPluginConfig.DirectionEpsilon) {
            return null;
        }

        double center = frame.ToLocal(AsPoint(pose.OfPoint(new XYZ(widthPlane.Offset, 0, 0)))).X;
        double halfWidth = ToInternalLength(widthMm) / 2;
        int towardWallEnd = missingLeft
            ? -1
            : 1;
        if(!Near(center - towardWallEnd * halfWidth, jambEdge)
           || towardWallEnd * (center + towardWallEnd * halfWidth - wallEnd) <= _lengthEpsilon) {
            return null;
        }

        double x = (head.XMin + head.XMax) / 2;
        double z = (jamb.ZMin + head.ZMax) / 2;
        var back = AsXyz(frame.ToWorld(x, -frame.Thickness / 2, z));
        var front = AsXyz(frame.ToWorld(x, frame.Thickness / 2, z));
        return geometry.Intersect(wall, back, front)?.Count == 0
            ? frame.ToWorld(center, 0, head.ZMax)
            : null;
    }

    // Сверяет отметку с верхней кромкой одного из откосов, в том числе с разорванным контуром.
    private static bool HasJambTop(Face face, WallFrame frame, XYZ along, (Reveal Sill, double Top) opening) {
        (var sill, var top) = opening;
        if(face is not PlanarFace plane
           || plane.FaceNormal.CrossProduct(along).GetLength() > PluginConfig.SystemPluginConfig.DirectionEpsilon) {
            return false;
        }

        double x = frame.ToLocal(AsPoint(plane.Origin)).X;
        double side = plane.FaceNormal.DotProduct(along) > 0
            ? sill.XMin
            : sill.XMax;
        if(!Near(x, side)) {
            return false;
        }

        var elevations = face.EdgeLoops
            .Cast<EdgeArray>()
            .SelectMany(loop => loop
                .Cast<Edge>())
            .Select(edge => {
                using var curve = edge.AsCurveFollowingFace(face);
                return frame.ToLocal(AsPoint(curve.GetEndPoint(0))).Z;
            });
        return Near(
            elevations
                .DefaultIfEmpty(double.NaN)
                .Max(),
            top);
    }

    // Положительная ось семейства отражается самим Transform; положение тела с выпусками не влияет на центр.
    private AlignmentPlanes ReadAnchor(
        IGeometryReadContext geometry,
        FamilyInstance instance,
        AlignmentPlanes axes) {
        if(instance.Location is not LocationPoint
           || axes is null
           || Math.Abs(axes.HeightNormal.Z - 1) > PluginConfig.SystemPluginConfig.DirectionEpsilon
           || Math.Abs(axes.CenterNormal.Z) > PluginConfig.SystemPluginConfig.DirectionEpsilon
           || Math.Abs(axes.LongitudinalNormal.Z) > PluginConfig.SystemPluginConfig.DirectionEpsilon) {
            return null;
        }

        var family = instance.Symbol.Family;
        if(geometry.GetOriginPlanes(family) is not { } planes) {
            return null;
        }

        bool Matches(FamilyInstanceReferenceType kind, string name) {
            var references = instance.GetReferences(kind);
            return references?.Count == 1 && instance.GetReferenceName(references[0]) == name;
        }

        return Matches(FamilyInstanceReferenceType.CenterLeftRight, planes.X)
               && Matches(FamilyInstanceReferenceType.CenterFrontBack, planes.Y)
               && Matches(FamilyInstanceReferenceType.CenterElevation, planes.Z)
            ? axes
            : null;
    }

    // Сопоставляет грани выреза, включая вырезы до низа и торцов прямой стены.
    private OpeningCut ReadCut(
        OpeningCutInput opening,
        (Wall Element, WallFrame Frame) cutWall,
        (List<Reveal> Reveals, List<Wall> Walls)? combined = null) {
        var geometry = opening.Geometry;
        var instance = opening.Instance;
        (var widthMm, var headHeightMm) = opening.Dimensions;
        (var wall, var frame) = cutWall;
        var reveals = combined?.Reveals ?? ReadCutReveals(opening, cutWall);
        if(reveals is null
           || reveals.Count is 0 or > 4
           || reveals
               .Any(face => face is null)
           || reveals
               .Select(face => face.Side)
               .Distinct()
               .Count()
           != reveals.Count) {
            return null;
        }

        var left = reveals.Find(face => face.Side == RevealSide.Left);
        var right = reveals.Find(face => face.Side == RevealSide.Right);
        var head = reveals.Find(face => face.Side == RevealSide.Head);
        var sill = reveals.Find(face => face.Side == RevealSide.Sill);
        bool missingBothJambs = left is null && right is null;
        if(head is null) {
            return null;
        }

        var walls = combined?.Walls ?? [wall];
        if(missingBothJambs && sill is null) {
            // Примыкания стен могут смещать торцы тела относительно концов оси.
            if(walls.Count != 1
               || (!ReachesWallEnd(walls, frame, head, true)
                   && !ReachesEndAboveHead(geometry, walls, frame, (head, true)))
               || (!ReachesWallEnd(walls, frame, head, false)
                   && !ReachesEndAboveHead(geometry, walls, frame, (head, false)))) {
                return null;
            }

            return ReadFullWidthOpenBottom(opening, cutWall, head);
        }

        if(missingBothJambs
           && (!ReachesWallEnd(walls, frame, head, true)
               || !ReachesWallEnd(walls, frame, head, false))) {
            return null;
        }

        bool missingJamb = left is null || right is null;
        bool needsLocalEnd = missingJamb && !missingBothJambs && !ReachesWallEnd(walls, frame, head, left is null);
        double bottom = (left ?? right)?.ZMin ?? sill.ZMin;
        if(!MatchesJamb(left, head.XMin, bottom, head.ZMax)
           || !MatchesJamb(right, head.XMax, bottom, head.ZMax)
           || (sill is not null
               && (!Near(sill.ZMin, bottom)
                   || !Near(sill.XMin, head.XMin)
                   || !Near(sill.XMax, head.XMax)))) {
            return null;
        }

        double width = head.XMax - head.XMin;
        double height = head.ZMax - bottom;
        if(height <= _lengthEpsilon) {
            return null;
        }

        double x = (head.XMin + head.XMax) / 2;
        double z = (head.ZMax + bottom) / 2;
        var front = AsXyz(frame.ToWorld(x, frame.Thickness / 2, z));
        var back = AsXyz(frame.ToWorld(x, -frame.Thickness / 2, z));
        if(walls
           .Any(w => geometry.Intersect(w, back, front)?.Count != 0)) {
            return null;
        }

        var top = frame.ToWorld(x, 0, head.ZMax);
        if(missingJamb
           && (missingBothJambs
               || sill is null
               || needsLocalEnd)
           && (MatchesLength(widthMm, width) != true
               || geometry.Document.GetElement(instance.LevelId) is not Level level
               || MatchesLength(headHeightMm, top.Z - level.ProjectElevation) != true)) {
            return null;
        }

        if(needsLocalEnd && !ReachesEndAboveHead(geometry, walls, frame, (head, left is null))) {
            return null;
        }

        var target = new AlignmentPlanes(top, frame.Along, frame.Normal, AsPoint(XYZ.BasisZ));
        return new OpeningCut(target, width, height);
    }

    // Метод проецирует грани выреза на локальные оси стены.
    private static List<Reveal> ReadCutReveals(OpeningCutInput opening, (Wall Element, WallFrame Frame) cutWall) {
        (var wall, var frame) = cutWall;
        return opening.Geometry.GetRevealFaces(wall)?[opening.Instance.Id]
            .Select(face => ReadReveal(face, frame, AsXyz(frame.Along)))
            .ToList();
    }

    // У выреза до обоих торцов и низа стены проверяет верхнюю грань и системную отметку низа проёма.
    private static OpeningCut ReadFullWidthOpenBottom(
        OpeningCutInput opening,
        (Wall Element, WallFrame Frame) cutWall,
        Reveal head) {
        var geometry = opening.Geometry;
        var instance = opening.Instance;
        (var widthMm, var headHeightMm) = opening.Dimensions;
        (var wall, var frame) = cutWall;
        double width = head.XMax - head.XMin;
        var top = frame.ToWorld((head.XMin + head.XMax) / 2, 0, head.ZMax);
        if(MatchesLength(widthMm, width) != true
           || geometry.Document.GetElement(instance.LevelId) is not Level level
           || !instance.IsExistsParam(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM)
           || instance.GetParam(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM) is not
               { HasValue: true, StorageType: StorageType.Double } sill) {
            return null;
        }

        double headHeight = top.Z - level.ProjectElevation;
        double height = headHeight - sill.AsDouble();
        if(MatchesLength(headHeightMm, headHeight) != true
           || !IsFiniteCoordinate(height)
           || height <= _lengthEpsilon
           || !geometry.HasNoMaterialBelow(wall, top.Z)
           || HasConflictingCut(geometry, instance, wall, frame)) {
            return null;
        }

        var target = new AlignmentPlanes(top, frame.Along, frame.Normal, AsPoint(XYZ.BasisZ));
        return new OpeningCut(target, width, height);
    }

    // У открытого сверху выреза пролёт задаёт нижняя грань или два боковых откоса.
    private (GeometryPoint Center, double Width, double JambHeight)? ReadOpenTop(
        OpeningCutInput opening,
        (Wall Element, WallFrame Frame) cutWall,
        (List<Reveal> Reveals, List<Wall> Walls)? combined = null) {
        var geometry = opening.Geometry;
        (var widthMm, var headHeightMm) = opening.Dimensions;
        (var wall, var frame) = cutWall;
        var reveals = combined?.Reveals ?? ReadCutReveals(opening, cutWall);
        var cutWalls = combined?.Walls;
        if(reveals is null
           || reveals.Count is not (2 or 3)
           || reveals
               .Any(r => r is null || r.Side == RevealSide.Head)
           || reveals
               .Select(reveal => reveal.Side)
               .Distinct()
               .Count()
           != reveals.Count) {
            return null;
        }

        var sill = reveals.Find(reveal => reveal.Side == RevealSide.Sill);
        var left = reveals.Find(reveal => reveal.Side == RevealSide.Left);
        var right = reveals.Find(reveal => reveal.Side == RevealSide.Right);
        var jamb = left ?? right;
        double xMin = sill?.XMin ?? left.XMin;
        double xMax = sill?.XMax ?? right.XMax;
        double bottom = sill?.ZMin ?? jamb.ZMin;
        double top = jamb.ZMax;
        if(!MatchesJamb(left, xMin, bottom, top)
           || !MatchesJamb(right, xMax, bottom, top)
           || (left is null
               && !ReachesWallEnd(cutWalls ?? [wall], frame, sill, true))
           || (right is null
               && !ReachesWallEnd(cutWalls ?? [wall], frame, sill, false))) {
            return null;
        }

        double width = xMax - xMin;
        double x = (xMin + xMax) / 2;
        var center = frame.ToWorld(x, 0, top);
        var level = geometry.Document.GetElement(opening.Instance.LevelId) as Level;
        if(MatchesLength(widthMm, width) != true
           || level is null
           || MatchesLength(headHeightMm, center.Z - level.ProjectElevation) != true) {
            return null;
        }

        double middle = (bottom + top) / 2;
        var front = AsXyz(frame.ToWorld(x, frame.Thickness / 2, middle));
        var back = AsXyz(frame.ToWorld(x, -frame.Thickness / 2, middle));
        bool empty = cutWalls is null
            ? geometry.Intersect(wall, back, front)?.Count == 0
            : cutWalls
                .All(w => geometry.Intersect(w, back, front)?.Count == 0);
        return empty
            ? (center, width, top - bottom)
            : null;
    }

    // Проверяет внешний торец всех разрезанных участков в общей системе координат.
    private static bool ReachesWallEnd(List<Wall> walls, WallFrame frame, Reveal span, bool missingLeft) {
        double end = missingLeft
            ? double.PositiveInfinity
            : double.NegativeInfinity;
        foreach(var wall in walls) {
            if(wall.Location is not LocationCurve { Curve: Line axis }) {
                return false;
            }

            double first = frame.ToLocal(AsPoint(axis.GetEndPoint(0))).X;
            double last = frame.ToLocal(AsPoint(axis.GetEndPoint(1))).X;
            end = missingLeft
                ? Math.Min(end, Math.Min(first, last))
                : Math.Max(end, Math.Max(first, last));
        }

        return Near(
            missingLeft
                ? span.XMin
                : span.XMax,
            end);
    }

    // Подтверждает укороченный торец профиля, измеряя тело стены над верхней гранью выреза.
    private static bool ReachesEndAboveHead(
        IGeometryReadContext geometry,
        List<Wall> walls,
        WallFrame frame,
        (Reveal Head, bool MissingLeft) edge) {
        (var head, var missingLeft) = edge;
        double center = (head.XMin + head.XMax) / 2;
        double z = head.ZMax + geometry.Document.Application.ShortCurveTolerance;
        var start = AsXyz(frame.ToWorld(center, 0, z));
        var direction = AsXyz(frame.Along)
                        * (missingLeft
                            ? -1
                            : 1);
        var intervals = new List<MaterialInterval>();
        foreach(var wall in walls) {
            var bounds = geometry.GetBounds(wall);
            if(bounds is null) {
                return false;
            }

            double reach = start.DistanceTo(AsXyz(bounds.Min)) + AsXyz(bounds.Min).DistanceTo(AsXyz(bounds.Max));
            var spans = geometry.Intersect(wall, start, start + direction * (reach + _lengthEpsilon));
            if(spans is null) {
                return false;
            }

            intervals.AddRange(spans);
        }

        var material = new ContinuousMaterial(MaterialInterval.Union(intervals), _lengthEpsilon);
        return material.LengthFeet is double length
               && Near(length, (head.XMax - head.XMin) / 2)
               && intervals
                   .All(interval => interval.End <= length + _lengthEpsilon);
    }

    // Проверяет плоскость и отметки бокового откоса, если он присутствует.
    private static bool MatchesJamb(Reveal jamb, double edge, double bottom, double top) {
        if(jamb is null) {
            return true;
        }

        double x = jamb.Side == RevealSide.Left
            ? jamb.XMin
            : jamb.XMax;
        return Near(x, edge) && Near(jamb.ZMin, bottom) && Near(jamb.ZMax, top);
    }

    // Признаёт только плоский прямоугольный откос через всю толщину без дополнительных петель.
    private static Reveal ReadReveal(Face face, WallFrame frame, XYZ xAxis) {
        if(face is not PlanarFace plane
           || face.EdgeLoops.Size != 1) {
            return null;
        }

        return ReadReveal(plane, face.EdgeLoops.get_Item(0), frame, xAxis);
    }

    // Проверяет отдельный прямоугольный фрагмент грани через всю толщину стены.
    private static Reveal ReadReveal(PlanarFace plane, EdgeArray edges, WallFrame frame, XYZ xAxis) {
        var normal = plane.FaceNormal;
        RevealSide side;
        if(normal.CrossProduct(XYZ.BasisZ).GetLength() <= PluginConfig.SystemPluginConfig.DirectionEpsilon) {
            side = normal.Z < 0
                ? RevealSide.Head
                : RevealSide.Sill;
        } else if(normal.CrossProduct(xAxis).GetLength() <= PluginConfig.SystemPluginConfig.DirectionEpsilon) {
            side = normal.DotProduct(xAxis) > 0
                ? RevealSide.Left
                : RevealSide.Right;
        } else {
            return null;
        }

        if(edges.Size < 4) {
            return null;
        }

        var points = new List<GeometryPoint>();
        foreach(Edge edge in edges) {
            using var curve = edge.AsCurveFollowingFace(plane);
            if(curve is not Line) {
                return null;
            }

            points.Add(frame.ToLocal(AsPoint(curve.GetEndPoint(0))));
        }

        var reveal = new Reveal(
            side,
            points
                .Min(p => p.X),
            points
                .Max(p => p.X),
            points
                .Min(p => p.Z),
            points
                .Max(p => p.Z));
        bool horizontal = side is RevealSide.Head or RevealSide.Sill;
        double min = horizontal
            ? reveal.XMin
            : reveal.ZMin;
        double max = horizontal
            ? reveal.XMax
            : reveal.ZMax;
        double halfThickness = frame.Thickness / 2;
        // Каждая из четырёх комбинаций координат должна принадлежать реальному углу грани.
        foreach(double span in new[] { min, max }) {
            foreach(double depth in new[] { -halfThickness, halfThickness }) {
                if(!points
                       .Any(p => Near(
                                     horizontal
                                         ? p.X
                                         : p.Z,
                                     span)
                                 && Near(p.Y, depth))) {
                    return null;
                }
            }
        }

        // Revit может разбить прямую сторону несколькими рёбрами, например на отметке уровня.
        for(int i = 0; i < points.Count; i++) {
            var start = points[i];
            var end = points[(i + 1) % points.Count];
            double a = horizontal
                ? start.X
                : start.Z;
            double b = horizontal
                ? end.X
                : end.Z;
            if(!(Near(a, b)
                 && (Near(a, min)
                     || Near(a, max)))
               && !(Near(start.Y, end.Y)
                    && Near(Math.Abs(start.Y), halfThickness))) {
                return null;
            }
        }

        return max - min > _lengthEpsilon
            ? reveal
            : null;
    }

    // Допуск используется только при проверке совпадения координат физических граней.
    private static bool Near(double a, double b) {
        return Math.Abs(a - b) <= _lengthEpsilon;
    }

    // Переводит единственное значение параметра в те же единицы, что измеренная геометрия.
    private static bool? MatchesLength(double? mm, double feet) {
        return mm.HasValue
            ? Near(UnitUtils.ConvertToInternalUnits(mm.Value, UnitTypeId.Millimeters), feet)
            : null;
    }

    // Направления Revit уже учитывают поворот и flips; флаги отражения повторно к ним не применяются.
    private static AlignmentPlanes GetPlacement(FamilyInstance instance) {
        using var transform = instance.GetTransform();
        var hand = instance.HandOrientation;
        var facing = instance.FacingOrientation;
        if(!IsFinitePoint(transform.Origin)
           || !IsFinitePoint(hand)
           || !IsFinitePoint(facing)
           || hand.IsZeroLength()
           || facing.IsZeroLength()) {
            return null;
        }

        var origin = AsPoint(transform.Origin);
        return transform.IsConformal
            ? new AlignmentPlanes(
                origin,
                AsPoint(transform.BasisX.Normalize()),
                AsPoint(transform.BasisY.Normalize()),
                AsPoint(transform.BasisZ.Normalize()))
            : null;
    }

    private readonly struct OpeningCutInput(
        IGeometryReadContext geometry,
        FamilyInstance instance,
        (double? WidthMm, double? HeadHeightMm) dimensions) {
        public IGeometryReadContext Geometry { get; } = geometry;
        public FamilyInstance Instance { get; } = instance;
        public (double? WidthMm, double? HeadHeightMm) Dimensions { get; } = dimensions;
    }
}

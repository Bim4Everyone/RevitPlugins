using System.Collections.Generic;
using System.Linq;

using RevitLintelsManager.Services.Geometry;

namespace RevitLintelsManager.Models;

/// <summary>Ширина по параметру и высота по фактическому вырезу проёма в миллиметрах.</summary>
internal sealed class ManagerOpeningSnapshot(
    ManagerFamilySnapshot element,
    string hostWallUniqueId,
    double? widthMm,
    double? heightMm,
    GeometryFacts geometry,
    string levelUniqueId,
    string cutWallUniqueId) {
    public string LevelUniqueId { get; } = levelUniqueId;
    public GeometryFacts Geometry { get; } = geometry;
    public ManagerFamilySnapshot Element { get; } = element;
    public string HostWallUniqueId { get; } = hostWallUniqueId;
    public string CutWallUniqueId { get; } = cutWallUniqueId ?? hostWallUniqueId;

    public IEnumerable<string> CutWallIds =>
        CutWallUniqueId is null
            ? []
            : (Geometry?.AdditionalCutWallIds ?? [])
            .Prepend(CutWallUniqueId);

    public double? WidthMm { get; } = widthMm;
    public double? HeightMm { get; } = heightMm;
    public double? HeadHeightMm { get; set; }

    /// <summary>Добавляет подтверждённую верхнюю грань до сопоставления с перемычками.</summary>
    internal ManagerOpeningSnapshot WithConfirmedCut(OpeningCut cut) {
        var confirmed = new GeometryFacts(Geometry.Placement, Geometry.Wall, cut, null, null) {
            AdditionalCutWallIds = Geometry.AdditionalCutWallIds
        };
        return new ManagerOpeningSnapshot(
            Element,
            HostWallUniqueId,
            WidthMm,
            RevitGeometry.ToMillimeters(cut.Height),
            confirmed,
            LevelUniqueId,
            CutWallUniqueId) { HeadHeightMm = HeadHeightMm };
    }

    /// <summary>Проверяет основную и дополнительные стены фактического выреза.</summary>
    internal bool IsCutWall(string id) {
        return id == CutWallUniqueId
               || Geometry?.AdditionalCutWallIds
                   .Contains(id)
               == true;
    }
}

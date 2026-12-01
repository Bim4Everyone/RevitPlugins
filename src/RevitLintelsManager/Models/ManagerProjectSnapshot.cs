using System.Collections.Generic;
using System.Linq;

namespace RevitLintelsManager.Models;

/// <summary>Факты исходного документа; ключ документа и поколение хранятся в ответе на запрос.</summary>
internal sealed class ManagerProjectSnapshot(IReadOnlyList<OpeningLintelMatch> matches, int unreadableCount,
    IReadOnlyDictionary<string, LintelCalculation> calculations, ProcessingReadData processingData) {
    public IReadOnlyList<OpeningLintelMatch> Matches { get; } = matches;
    public int UnreadableCount { get; } = unreadableCount;
    public IReadOnlyDictionary<string, LintelCalculation> Calculations { get; } = calculations;
    public ProcessingReadData ProcessingData { get; } = processingData;
    internal ISet<long> _scopeIds { get; set; }
}

/// <summary>Общие факты экземпляра семейства; числовой ID хранится в Information.</summary>
internal sealed class ManagerFamilySnapshot(string uniqueId, string familyUniqueId, string typeUniqueId,
    string typeName, ManagerElementInfo information) {
    public string UniqueId { get; } = uniqueId;
    public string FamilyUniqueId { get; } = familyUniqueId;
    public string TypeUniqueId { get; } = typeUniqueId;
    public string TypeName { get; } = typeName;
    public ManagerElementInfo Information { get; } = information;
}

/// <summary>Ширина по параметру и высота по фактическому вырезу проёма в миллиметрах.</summary>
internal sealed class ManagerOpeningSnapshot(ManagerFamilySnapshot element, string hostWallUniqueId,
    double? widthMm, double? heightMm, GeometryFacts geometry, string levelUniqueId, string cutWallUniqueId) {
    public string LevelUniqueId { get; } = levelUniqueId;
    public GeometryFacts Geometry { get; } = geometry;
    public ManagerFamilySnapshot Element { get; } = element;
    public string HostWallUniqueId { get; } = hostWallUniqueId;
    public string CutWallUniqueId { get; } = cutWallUniqueId ?? hostWallUniqueId;
    internal IEnumerable<string> _cutWallIds => CutWallUniqueId is null ? [] :
        (Geometry?._additionalCutWallIds ?? []).Prepend(CutWallUniqueId);
    /// <summary>Проверяет основную и дополнительные стены фактического выреза.</summary>
    internal bool IsCutWall(string id) => id == CutWallUniqueId || Geometry?._additionalCutWallIds.Contains(id) == true;
    public double? WidthMm { get; } = widthMm;
    public double? HeightMm { get; } = heightMm;
    internal double? _headHeightMm { get; set; }
}

/// <summary>Значения настроенных параметров перемычки; опирание прочитано из параметров.</summary>
internal sealed class ManagerLintelSnapshot(ManagerFamilySnapshot element, double? openingWidthMm,
    double? wallThicknessMm, double? leftBearingMm, double? rightBearingMm,
    int? leftCorner, int? rightCorner, int? leftWelding, int? rightWelding, GeometryFacts geometry,
    string levelUniqueId, string createdPhaseUniqueId) {
    public string LevelUniqueId { get; } = levelUniqueId;
    public string CreatedPhaseUniqueId { get; } = createdPhaseUniqueId;
    public GeometryFacts Geometry { get; } = geometry;
    public ManagerFamilySnapshot Element { get; } = element;
    public double? OpeningWidthMm { get; } = openingWidthMm;
    public double? WallThicknessMm { get; } = wallThicknessMm;
    public double? LeftBearingMm { get; } = leftBearingMm;
    public double? RightBearingMm { get; } = rightBearingMm;
    public int? LeftCorner { get; } = leftCorner;
    public int? RightCorner { get; } = rightCorner;
    public int? LeftWelding { get; } = leftWelding;
    public int? RightWelding { get; } = rightWelding;
}

/// <summary>Ключи стены и толщина из свойств экземпляра.</summary>
internal sealed class ManagerWallSnapshot(string uniqueId, string typeUniqueId, double? widthMm) {
    public string UniqueId { get; } = uniqueId;
    public string TypeUniqueId { get; } = typeUniqueId;
    public double? WidthMm { get; } = widthMm;
}

/// <summary>Стадии элемента; пустая строка означает явно неназначенную стадию.</summary>
internal sealed class ManagerElementPhases(string createdName, string demolishedName,
    long? createdId = null, long? demolishedId = null) {
    public string CreatedName { get; } = createdName;
    public string DemolishedName { get; } = demolishedName;
    public long? CreatedId { get; } = createdId;
    public long? DemolishedId { get; } = demolishedId;

    /// <summary>Сравнивает идентичность и отображаемые имена стадий.</summary>
    public bool HasSameValues(ManagerElementPhases other) {
        return other is not null && CreatedId == other.CreatedId && DemolishedId == other.DemolishedId
            && CreatedName == other.CreatedName && DemolishedName == other.DemolishedName;
    }
}

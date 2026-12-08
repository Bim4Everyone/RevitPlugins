using System.Collections.Generic;

using Autodesk.Revit.DB;

using RevitLintelsManager.Models;
using RevitLintelsManager.Services.Geometry;

namespace RevitLintelsManager.Services.Processing;

/// <summary>Краткоживущие данные проверенной пары только для синхронного вызова в API-контексте.</summary>
internal sealed class ProcessingTarget(Document document, FamilyInstance opening, FamilyInstance lintel,
    OpeningLintelMatch match, LintelCalculation calculation) {
    public Document Document { get; } = document;
    public FamilyInstance Opening { get; } = opening;
    public FamilyInstance Lintel { get; } = lintel;
    public OpeningLintelMatch Match { get; } = match;
    public OpeningLintelMatch InstalledPair { get; internal set; }
    public ManagerLintelSnapshot CorrectedLintel { get; set; }
    public FamilyInstance InstalledLintel { get; internal set; }
    public LintelCalculation Calculation { get; } = calculation;
    public LintelComparison Comparison { get; internal set; }
    public CorrectionSnapshot BeforeCorrection { get; internal set; }
    public IGeometryReadContext LockGeometry { get; internal set; }
    public string CreatedLockId { get; internal set; }
    public IReadOnlyList<(long Owner, long Parameter, bool HasValue, object Value)> OriginalLockParameters { get; internal set; }
}

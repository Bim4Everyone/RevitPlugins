using Autodesk.Revit.DB;

using dosymep.Revit;

namespace RevitLintelsManager.Services.Project;

internal sealed class OpeningPlaneEntry(FamilyInstance instance, (string Name, double Offset) plane) {
    internal readonly string _key = instance.UniqueId;
    internal readonly long _familyId = instance.Symbol.Family.Id.GetIdValue();
    internal readonly long _typeId = instance.GetTypeId().GetIdValue();
    internal readonly long? _hostId = instance.Host?.Id.GetIdValue();
    internal readonly long? _hostTypeId = instance.Host?.GetTypeId().GetIdValue();
    internal readonly (string Name, double Offset) _plane = plane;
}

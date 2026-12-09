using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Revit;

using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.Services.Project;

internal sealed class FamilyEntry(Family family) {
    internal readonly string _key = family.UniqueId;

    internal readonly HashSet<long> _types = family.GetFamilySymbolIds()
        .Select(id => (long) id.GetIdValue())
        .ToHashSet();

    internal ManagerConfigSnapshot _config;
    internal LintelDefinitionFacts _definition;
}

using System;
using System.Collections.Generic;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;

namespace RevitLintelsManager.Models;

/// <summary>Семейство каталога с отложенным чтением параметров по типу и первому экземпляру.</summary>
internal sealed class RevitFamily(
    Family family,
    IEnumerable<FamilySymbol> symbols,
    Func<(IList<RevitParam> Parameters, IList<RevitParam> InstanceParameters)> readParameters) {
    private readonly Lazy<(IList<RevitParam> Parameters, IList<RevitParam> InstanceParameters)> _parameters =
        new(readParameters);

    public Family Family { get; } = family;
    public IEnumerable<FamilySymbol> FamilySymbols { get; } = symbols;
    public IEnumerable<RevitParam> OrderedParams => _parameters.Value.Parameters;
    public IEnumerable<RevitParam> InstanceParams => _parameters.Value.InstanceParameters;
    public FamilyInstance SampleInstance { get; set; }
}

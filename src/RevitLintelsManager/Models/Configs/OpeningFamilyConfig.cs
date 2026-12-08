using System.Collections.Generic;

namespace RevitLintelsManager.Models.Configs;

internal class OpeningFamilyConfig(IEnumerable<RevitFamily> revitOpeningFamily, string lintelOpeningWidth) {

    public IEnumerable<RevitFamily> RevitOpeningFamily { get; } = revitOpeningFamily;
    public string LintelOpeningWidth { get; } = lintelOpeningWidth;
}

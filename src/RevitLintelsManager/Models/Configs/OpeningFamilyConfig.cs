using System.Collections.Generic;


namespace RevitLintelsManager.Models.Configs;

internal class OpeningFamilyConfig {
    public IEnumerable<RevitFamily> RevitOpeningFamily { get; set; }
    public string LintelOpeningWidth { get; set; }
}

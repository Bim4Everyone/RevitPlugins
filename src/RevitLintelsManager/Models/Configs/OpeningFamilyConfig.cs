using System.Collections.Generic;


namespace RevitLintelsManager.Models.Configs;

public class OpeningFamilyConfig {
    public IEnumerable<RevitFamily> RevitOpeningFamily { get; set; }
    public string LintelOpeningWidth { get; set; }
}

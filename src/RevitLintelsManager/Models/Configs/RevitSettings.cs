using dosymep.Bim4Everyone.ProjectConfigs;

using RevitLintelsManager.Models.Settings;

namespace RevitLintelsManager.Models.Configs;

internal class RevitSettings : ProjectSettings {

    public override string ProjectName { get; set; }
    public LintelManagerSettings LintelManagerSettings { get; set; }
}

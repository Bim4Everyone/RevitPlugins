using RevitClashDetective.Models;
using RevitClashDetective.ViewModels.ClashDetective;

namespace RevitClashDetective.Services;

internal interface IChecksRevitService {
    string RevitVersion { get; }
    string FileDialogPath { get; }
    ChecksConfig GetChecksConfig();
    ChecksInitializationData GetInitializationData(ChecksConfig checksConfig);
    FilterProviderViewModel[] GetFilterProviders();
    ChecksConfig Load(string fileName);
    string[] GetExistingReportNames(ChecksConfig checksConfig);
    void Export(ChecksConfig checksConfig, string fileName);
    void SaveProject(ChecksConfig checksConfig);
    void RunCheck(CheckViewModel check);
}

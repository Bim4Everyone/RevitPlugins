using System.Collections.Generic;

using RevitClashDetective.Models;
using RevitClashDetective.Models.Interfaces;
using RevitClashDetective.ViewModels.Checks;

namespace RevitClashDetective.Services;

internal interface IChecksRevitService {
    string RevitVersion { get; }
    string FileDialogPath { get; }
    ChecksConfig GetChecksConfig();
    ChecksInitializationData GetInitializationData(ChecksConfig checksConfig);
    FilterProviderViewModel[] GetFilterProviders();
    ChecksConfig Load(string fileName);
    string[] GetExistingReportNames(ChecksConfig checksConfig);
    (List<IProvider> Main, List<IProvider> Other) GetReportProviders(string reportName);
    void Export(ChecksConfig checksConfig, string fileName);
    void SaveProject(ChecksConfig checksConfig);
    void RunCheck(CheckViewModel check);
}

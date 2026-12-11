using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.ProjectConfigs;
using dosymep.SimpleServices;

using RevitClashDetective.Models;
using RevitClashDetective.Models.ClashDetection;
using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Models.FilterModel;
using RevitClashDetective.Models.Filtration;
using RevitClashDetective.Models.Interfaces;
using RevitClashDetective.ViewModels.Checks;

namespace RevitClashDetective.Services;

internal sealed class ChecksRevitService : IChecksRevitService {
    private readonly RevitRepository _revitRepository;
    private readonly FilterContextsProvider _filterContextsProvider;
    private readonly IProgressDialogFactory _progressDialogFactory;
    private readonly ILocalizationService _localizationService;

    public ChecksRevitService(
        RevitRepository revitRepository,
        FilterContextsProvider filterContextsProvider,
        IProgressDialogFactory progressDialogFactory,
        ILocalizationService localizationService) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        _filterContextsProvider = filterContextsProvider
            ?? throw new ArgumentNullException(nameof(filterContextsProvider));
        _progressDialogFactory = progressDialogFactory
            ?? throw new ArgumentNullException(nameof(progressDialogFactory));
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
    }

    public string RevitVersion => ModuleEnvironment.RevitVersion;
    public string FileDialogPath => _revitRepository.GetFileDialogPath();

    public ChecksConfig GetChecksConfig() {
        string path = System.IO.Path.Combine(
            _revitRepository.GetObjectName(),
            _revitRepository.GetDocumentName());
        return ChecksConfig.GetChecksConfig(path, _revitRepository.Doc);
    }

    public ChecksInitializationData GetInitializationData(ChecksConfig checksConfig) {
        if(checksConfig is null) {
            throw new ArgumentNullException(nameof(checksConfig));
        }

        string documentName = _revitRepository.GetDocumentName();
        string[] reportNames = GetExistingReportNames(checksConfig);
        return new ChecksInitializationData(documentName, GetFiles(), reportNames);
    }

    public FilterProviderViewModel[] GetFilterProviders() {
        string path = System.IO.Path.Combine(
            _revitRepository.GetObjectName(),
            _revitRepository.GetDocumentName());
        var config = FiltersConfig.GetFiltersConfig(
            path, _revitRepository.Doc, _localizationService.GetLocalizedString("SearchSetsPage.Error.LegacyFormat"));
        return _filterContextsProvider.GetFilterContexts(config)
            .Select(item => new FilterProviderViewModel(item))
            .ToArray();
    }

    public string[] GetExistingReportNames(ChecksConfig checksConfig) {
        if(checksConfig is null) {
            throw new ArgumentNullException(nameof(checksConfig));
        }

        string documentName = _revitRepository.GetDocumentName();
        string objectName = _revitRepository.GetObjectName();
        return checksConfig.Checks
            .Select(check => $"{documentName}_{check.Name}")
            .Where(reportName => ClashesConfig.GetClashesConfig(objectName, reportName).Clashes.Count > 0)
            .ToArray();
    }

    public ChecksConfig Load(string fileName) {
        _revitRepository.CommonConfig.LastRunPath = System.IO.Path.GetDirectoryName(fileName);
        _revitRepository.CommonConfig.SaveProjectConfig();
        var configLoader = new ConfigLoader(_revitRepository.Doc);
        return configLoader.Load<ChecksConfig>(fileName);
    }

    public void Export(ChecksConfig checksConfig, string fileName) {
        var configSaver = new ConfigSaver(_revitRepository.Doc);
        configSaver.Save(checksConfig, fileName);
        _revitRepository.CommonConfig.LastRunPath = System.IO.Path.GetDirectoryName(fileName);
        _revitRepository.CommonConfig.SaveProjectConfig();
    }

    public void SaveProject(ChecksConfig checksConfig) {
        checksConfig.SaveProjectConfig();
    }

    public void RunCheck(CheckViewModel check) {
        var config = ClashesConfig.GetClashesConfig(_revitRepository.GetObjectName(), check.ReportName);
        var firstFiles = check.FirstSelection.SelectedFiles;
        var first = CreateProviders(firstFiles, check.FirstSelection.SelectedProviders);
        var second = CreateProviders(check.SecondSelection.SelectedFiles, check.SecondSelection.SelectedProviders);
        (var mainProviders, var otherProviders) = OrderProviders(firstFiles, first, second);
        var detector = new ClashDetector(_revitRepository, mainProviders, otherProviders);
        var newClashes = detector.FindClashes(_progressDialogFactory);
        config.Clashes = ClashesMarker.MarkSolvedClashes(newClashes, config.Clashes).ToList();
        config.SaveProjectConfig();
    }

    public (List<IProvider> Main, List<IProvider> Other) GetReportProviders(string reportName) {
        string documentName = _revitRepository.GetDocumentName();
        var check = GetChecksConfig().Checks.FirstOrDefault(item => $"{documentName}_{item.Name}" == reportName);
        if(check is null) {
            return ([], []);
        }

        var files = GetFiles().ToArray();
        var filters = GetFilterProviders();
        var firstFiles = files.Where(file => check.FirstSelection.Files.Contains(
            file.Name, StringComparer.CurrentCultureIgnoreCase)).ToArray();
        var secondFiles = files.Where(file => check.SecondSelection.Files.Contains(
            file.Name, StringComparer.CurrentCultureIgnoreCase));
        var first = CreateProviders(firstFiles, filters.Where(filter => check.FirstSelection.Filters.Contains(
            filter.Name, StringComparer.CurrentCultureIgnoreCase)));
        var second = CreateProviders(secondFiles, filters.Where(filter => check.SecondSelection.Filters.Contains(
            filter.Name, StringComparer.CurrentCultureIgnoreCase)));
        return OrderProviders(firstFiles, first, second);
    }

    private IEnumerable<FileViewModel> GetFiles() {
        return _revitRepository.GetRevitLinkInstances()
            .Select(item => new FileViewModel(item.GetLinkDocument(), item.GetTransform()))
            .Append(new FileViewModel(_revitRepository.Doc, Transform.Identity));
    }

    private List<IProvider> CreateProviders(
        IEnumerable<FileViewModel> files,
        IEnumerable<FilterProviderViewModel> filters) {
        var selectedFilters = filters.ToArray();
        return files.SelectMany(file => selectedFilters.Select(filter => filter.GetProvider(file.Doc, file.Transform)))
            .ToList();
    }

    private (List<IProvider> Main, List<IProvider> Other) OrderProviders(
        IEnumerable<FileViewModel> firstFiles,
        List<IProvider> first,
        List<IProvider> second) {
        string documentName = _revitRepository.GetDocumentName();
        return firstFiles.Any(file => file.Name == documentName) ? (first, second) : (second, first);
    }
}

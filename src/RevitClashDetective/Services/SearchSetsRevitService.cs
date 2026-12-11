using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;


using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.ProjectConfigs;
using dosymep.SimpleServices;

using RevitClashDetective.Models;
using RevitClashDetective.Models.FilterModel;
using RevitClashDetective.Models.Filtration;

namespace RevitClashDetective.Services;

internal sealed class SearchSetsRevitService : ISearchSetsRevitService {
    private readonly RevitRepository _revitRepository;
    private readonly ILocalizationService _localizationService;

    public SearchSetsRevitService(RevitRepository revitRepository, ILocalizationService localizationService) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
    }

    public string FileDialogPath => _revitRepository.GetFileDialogPath();

    public SearchSetsInitializationData GetInitializationData() {
        return new SearchSetsInitializationData(
            GetFiltersConfig(),
            new FilterDataProvider(_revitRepository).CreateDataProvider());
    }

    public FiltersConfig Load(string fileName) {
        var serializer = new FiltersConfigSerializer(
            _revitRepository.Doc,
            _localizationService.GetLocalizedString("SearchSetsPage.Error.LegacyFormat"));
        var config = serializer.Deserialize<FiltersConfig>(File.ReadAllText(fileName));
        config.Serializer = serializer;
        _revitRepository.CommonConfig.LastRunPath = Path.GetDirectoryName(fileName);
        _revitRepository.CommonConfig.SaveProjectConfig();
        return config;
    }

    public void SaveProject(ICollection<FilterSettings> filters) {
        CreateFiltersConfig(filters).SaveProjectConfig();
    }

    public void Export(ICollection<FilterSettings> filters, string fileName) {
        new ConfigSaver(_revitRepository.Doc).Save(CreateFiltersConfig(filters), fileName);
        _revitRepository.CommonConfig.LastRunPath = Path.GetDirectoryName(fileName);
        _revitRepository.CommonConfig.SaveProjectConfig();
    }

    private FiltersConfig CreateFiltersConfig(ICollection<FilterSettings> filters) {
        var config = GetFiltersConfig();
        config.FilterSettings = filters.ToList();
        config.RevitVersion = ModuleEnvironment.RevitVersion;
        return config;
    }

    private FiltersConfig GetFiltersConfig() {
        string path = Path.Combine(_revitRepository.GetObjectName(), _revitRepository.GetDocumentName());
        return FiltersConfig.GetFiltersConfig(
            path, _revitRepository.Doc, _localizationService.GetLocalizedString("SearchSetsPage.Error.LegacyFormat"));
    }
}

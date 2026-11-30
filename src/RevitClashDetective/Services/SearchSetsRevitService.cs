using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.ProjectConfigs;

using RevitClashDetective.Models;
using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Models.FilterModel;
using RevitClashDetective.Models.Filtration;
using RevitClashDetective.ViewModels.SearchSet;

namespace RevitClashDetective.Services;

internal sealed class SearchSetsRevitService : ISearchSetsRevitService {
    private readonly RevitRepository _revitRepository;

    public SearchSetsRevitService(RevitRepository revitRepository) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
    }

    public string FileDialogPath => _revitRepository.GetFileDialogPath();

    public SearchSetsInitializationData GetInitializationData() {
        return new SearchSetsInitializationData(
            GetFiltersConfig(),
            new FilterDataProvider(_revitRepository).CreateDataProvider());
    }

    public FiltersConfig Load(string fileName) {
        _revitRepository.CommonConfig.LastRunPath = Path.GetDirectoryName(fileName);
        _revitRepository.CommonConfig.SaveProjectConfig();
        return new ConfigLoader(_revitRepository.Doc).Load<FiltersConfig>(fileName);
    }

    public void SaveProject(ICollection<FilterSettings> filters) {
        CreateFiltersConfig(filters).SaveProjectConfig();
    }

    public void Export(ICollection<FilterSettings> filters, string fileName) {
        new ConfigSaver(_revitRepository.Doc).Save(CreateFiltersConfig(filters), fileName);
        _revitRepository.CommonConfig.LastRunPath = Path.GetDirectoryName(fileName);
        _revitRepository.CommonConfig.SaveProjectConfig();
    }

    public void ShowElements(SearchSetViewModel setToHide, SearchSetViewModel visibleSet) {
        _revitRepository.ShowElements(setToHide.GetRevitFilter(), visibleSet.GetCategories());
    }

    public void SelectAndShowElement(IEnumerable<ElementModel> elements) {
        _revitRepository.SelectAndShowElement(elements);
    }

    private FiltersConfig CreateFiltersConfig(ICollection<FilterSettings> filters) {
        var config = GetFiltersConfig();
        config.FilterSettings = filters.ToList();
        config.Filters = LegacyConfigPoison.Create(_revitRepository);
        config.RevitVersion = ModuleEnvironment.RevitVersion;
        return config;
    }

    private FiltersConfig GetFiltersConfig() {
        string path = Path.Combine(_revitRepository.GetObjectName(), _revitRepository.GetDocumentName());
        return FiltersConfig.GetFiltersConfig(path, _revitRepository.Doc);
    }
}

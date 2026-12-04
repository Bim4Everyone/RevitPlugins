using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.ProjectConfigs;
using dosymep.Revit;
using dosymep.SimpleServices;

using RevitClashDetective.Models;
using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Models.FilterModel;
using RevitClashDetective.Models.Filtration;
using RevitClashDetective.ViewModels.SearchSet;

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

    public void ShowElements(SearchSetViewModel setToHide, SearchSetViewModel visibleSet) {
        try {
            var filterToHide = setToHide.GetRevitFilter();
            var categoriesToShow = visibleSet.GetCategories();
            if(filterToHide is null) {
                throw new ArgumentNullException(nameof(filterToHide));
            }
            if(categoriesToShow is null) {
                throw new ArgumentNullException(nameof(categoriesToShow));
            }

            var view = _revitRepository.GetClashView();
            _revitRepository.UiApplication.ActiveUIDocument.ActiveView = view;
            HighlightFilter(view, filterToHide, categoriesToShow);
        } catch(AccessViolationException) {
            throw new InvalidOperationException(
                _localizationService.GetLocalizedString("SearchSetsPage.Error.DocumentClosed"));
        } catch(Autodesk.Revit.Exceptions.ApplicationException) {
            throw new InvalidOperationException(
                _localizationService.GetLocalizedString("SearchSetsPage.Error.DocumentInactive"));
        }
    }

    public void SelectAndShowElement(IEnumerable<ElementModel> elements) {
        _revitRepository.SelectAndShowElement(elements);
    }

    private void HighlightFilter(
        View3D view,
        ElementFilter filterToHide,
        ICollection<BuiltInCategory> categoriesToShow) {
        try {
            using var transaction = _revitRepository.Doc.StartTransaction("Выделение элементов коллизии");
            view.IsSectionBoxActive = false;
            var uiView = _revitRepository.UiApplication.ActiveUIDocument.GetOpenUIViews()
                .FirstOrDefault(item => item.ViewId == view.Id);
            uiView?.ZoomToFit();
            var parameterFiltersToHide = GetHighlightFilters(view, filterToHide, categoriesToShow);
            view = _revitRepository.RemoveFilters(view);
            foreach(var parameterFilter in parameterFiltersToHide) {
                view.AddFilter(parameterFilter.Id);
                view.SetFilterVisibility(parameterFilter.Id, false);
            }
            foreach(var category in _revitRepository.GetLineCategoriesToHide()) {
                view.SetCategoryHidden(category, true);
            }
            transaction.Commit();
        } catch(Autodesk.Revit.Exceptions.ApplicationException) {
            throw new InvalidOperationException(
                _localizationService.GetLocalizedString("SearchSetsPage.Error.HighlightFailed"));
        }
    }

    private ICollection<ParameterFilterElement> GetHighlightFilters(
        View3D view,
        ElementFilter filterToHide,
        ICollection<BuiltInCategory> categoriesToShow) {
        string username = _revitRepository.Doc.Application.Username;
        List<ParameterFilterElement> parameterFilters = [];
        try {
            parameterFilters.Add(_revitRepository.ParameterFilterProvider.CreateParameterFilter(
                _revitRepository.Doc,
                $"{RevitRepository.FiltersNamePrefix}поисковый_набор_инвертированный_{username}",
                filterToHide,
                categoriesToShow));
        } catch(Autodesk.Revit.Exceptions.ApplicationException) {
        }
        parameterFilters.Add(_revitRepository.ParameterFilterProvider.GetExceptCategoriesFilter(
            _revitRepository.Doc,
            view,
            categoriesToShow,
            $"{RevitRepository.FiltersNamePrefix}категории_не_поискового_набора_{username}"));
        return parameterFilters;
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

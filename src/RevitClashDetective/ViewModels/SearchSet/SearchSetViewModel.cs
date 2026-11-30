using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using Bim4Everyone.RevitFiltration.Controls;

using dosymep.WPF.ViewModels;

using RevitClashDetective.Models;
using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Models.Filtration;
using RevitClashDetective.Services;

namespace RevitClashDetective.ViewModels.SearchSet;
internal class SearchSetViewModel : BaseViewModel {
    private readonly RevitRepository _revitRepository;
    private readonly List<ElementModel> _elements = [];

    public SearchSetViewModel(RevitRepository revitRepository,
        ILogicalFilterContext filterContext,
        bool inverted) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        FilterContext = filterContext ?? throw new ArgumentNullException(nameof(filterContext));
        Inverted = inverted;
        InitializeGrid();
    }

    public SearchSetViewModel(
        RevitRepository revitRepository,
        ILogicalFilterContext filterContext,
        bool inverted,
        IEnumerable<SearchSetRow> rows,
        IModelessRevitOperations operations,
        ISearchSetsRevitService searchSetsRevitService) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        FilterContext = filterContext ?? throw new ArgumentNullException(nameof(filterContext));
        Inverted = inverted;
        Grid = new GridControlViewModel(_revitRepository, rows, operations, searchSetsRevitService);
    }

    public ILogicalFilterContext FilterContext { get; }

    /// <summary>
    /// True - в набор попадают элементы заданных категорий, которые не проходят правила фильтра
    /// </summary>
    public bool Inverted { get; }

    public GridControlViewModel Grid { get; private set; }

    /// <summary>
    /// Возвращает фильтр элементов набора в активном документе
    /// </summary>
    public ElementFilter GetRevitFilter() {
        return FilterContext.GetFilter().Build(_revitRepository.Doc, GetFilterBuildOptions());
    }

    /// <summary>
    /// Возвращает категории, заданные в наборе
    /// </summary>
    public ICollection<BuiltInCategory> GetCategories() {
        return FilterContext.SelectedCategories;
    }

    public static SearchSetRow[] PrepareRows(
        RevitRepository revitRepository,
        ILogicalFilterContext filterContext,
        bool inverted) {
        if(revitRepository is null) {
            throw new ArgumentNullException(nameof(revitRepository));
        }
        if(filterContext is null) {
            throw new ArgumentNullException(nameof(filterContext));
        }

        return revitRepository.DocInfos
            .SelectMany(docInfo => FindElements(revitRepository, filterContext, inverted, docInfo))
            .Select(element => GridControlViewModel.CreateRow(revitRepository, element))
            .Where(row => row is not null)
            .ToArray();
    }

    private void InitializeGrid() {
        foreach(var docInfo in _revitRepository.DocInfos) {
            _elements.AddRange(FindElements(docInfo));
        }

        Grid = new GridControlViewModel(_revitRepository, _elements);
    }

    private IEnumerable<ElementModel> FindElements(DocInfo docInfo) {
        return FindElements(_revitRepository, FilterContext, Inverted, docInfo);
    }

    private static IEnumerable<ElementModel> FindElements(
        RevitRepository revitRepository,
        ILogicalFilterContext filterContext,
        bool inverted,
        DocInfo docInfo) {
        var categories = filterContext.SelectedCategories.ToList();
        return new FilteredElementCollector(docInfo.Doc)
            .WherePasses(new ElementMulticategoryFilter(categories))
            .WhereElementIsNotElementType()
            .WherePasses(filterContext.GetFilter().Build(docInfo.Doc, GetFilterBuildOptions(inverted)))
            .Where(item => item != null && item.IsValidObject)
            .ToArray()
            .Select(e => new ElementModel(e, docInfo.Transform));
    }

    private Bim4Everyone.RevitFiltration.Options GetFilterBuildOptions() {
        return GetFilterBuildOptions(Inverted);
    }

    private static Bim4Everyone.RevitFiltration.Options GetFilterBuildOptions(bool inverted) {
        return inverted ? FilterBuildOptions.CreateInverted() : FilterBuildOptions.Create();
    }
}

using System.Collections.Generic;

using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Models.FilterModel;
using RevitClashDetective.Models.Filtration;
using RevitClashDetective.ViewModels.SearchSet;

namespace RevitClashDetective.Services;

internal interface ISearchSetsRevitService {
    string FileDialogPath { get; }
    SearchSetsInitializationData GetInitializationData();
    FiltersConfig Load(string fileName);
    void SaveProject(ICollection<FilterSettings> filters);
    void Export(ICollection<FilterSettings> filters, string fileName);
    void ShowElements(SearchSetViewModel setToHide, SearchSetViewModel visibleSet);
    void SelectAndShowElement(IEnumerable<ElementModel> elements);
}

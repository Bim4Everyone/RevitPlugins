using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Data;
using System.Windows.Input;

using Autodesk.Revit.DB;

using dosymep.Revit;
using dosymep.WPF.Commands;

using RevitClashDetective.Models;
using RevitClashDetective.Models.Clashes;

namespace RevitClashDetective.ViewModels.SearchSet;

internal class GridControlViewModel {
    private readonly RevitRepository _revitRepository;

    public GridControlViewModel(RevitRepository revitRepository, IEnumerable<ElementModel> elements) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        if(elements is null) {
            throw new ArgumentNullException(nameof(elements));
        }

        Rows = new ListCollectionView(elements.Select(CreateRow).Where(row => row is not null).ToArray());
        SelectCommand = RelayCommand.Create<SearchSetRow>(SelectElement, row => row is not null);
    }

    public ListCollectionView Rows { get; }

    public ICommand SelectCommand { get; }

    private SearchSetRow CreateRow(ElementModel model) {
        var element = model.GetElement(_revitRepository.DocInfos);
        if(element is null) {
            return null;
        }

        var type = element.GetTypeId().IsNotNull()
            ? element.Document.GetElement(element.GetTypeId()) as ElementType
            : null;
        return new SearchSetRow(
            model,
            RevitRepository.GetDocumentName(element.Document),
            element.Category?.Name,
            element.Id.GetIdValue(),
            type?.FamilyName,
            element.Name);
    }

    private void SelectElement(SearchSetRow row) {
        _revitRepository.SelectAndShowElement([row.Element]);
    }

}

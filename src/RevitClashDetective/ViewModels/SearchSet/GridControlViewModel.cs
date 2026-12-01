using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Input;

using Autodesk.Revit.DB;

using dosymep.Revit;
using dosymep.WPF.Commands;

using RevitClashDetective.Models;
using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Services;

namespace RevitClashDetective.ViewModels.SearchSet;

internal class GridControlViewModel {
    private readonly RevitRepository _revitRepository;
    private readonly IModelessRevitOperations _operations;
    private readonly ISearchSetsRevitService _searchSetsRevitService;

    public GridControlViewModel(RevitRepository revitRepository, IEnumerable<ElementModel> elements) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        if(elements is null) {
            throw new ArgumentNullException(nameof(elements));
        }

        Rows = new ListCollectionView(elements.Select(CreateRow).Where(row => row is not null).ToArray());
        SelectCommand = RelayCommand.Create<SearchSetRow>(SelectElement, row => row is not null);
    }

    public GridControlViewModel(
        RevitRepository revitRepository,
        IEnumerable<SearchSetRow> rows,
        IModelessRevitOperations operations,
        ISearchSetsRevitService searchSetsRevitService) {
        _revitRepository = revitRepository ?? throw new ArgumentNullException(nameof(revitRepository));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _searchSetsRevitService = searchSetsRevitService
                                  ?? throw new ArgumentNullException(nameof(searchSetsRevitService));
        if(rows is null) {
            throw new ArgumentNullException(nameof(rows));
        }

        Rows = new ListCollectionView(rows.ToArray());
        SelectCommand = RelayCommand.CreateAsync<SearchSetRow>(SelectElementAsync, row => row is not null);
    }

    public ListCollectionView Rows { get; }

    public ICommand SelectCommand { get; }

    public void GroupBy(string property) {
        using(Rows.DeferRefresh()) {
            Rows.GroupDescriptions.Clear();
            if(!string.IsNullOrEmpty(property)) {
                Rows.GroupDescriptions.Add(new PropertyGroupDescription(property));
            }
        }
    }

    public static SearchSetRow CreateRow(RevitRepository revitRepository, ElementModel model) {
        var element = model.GetElement(revitRepository.DocInfos);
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

    private SearchSetRow CreateRow(ElementModel model) {
        return CreateRow(_revitRepository, model);
    }

    private void SelectElement(SearchSetRow row) {
        _revitRepository.SelectAndShowElement([row.Element]);
    }

    private async Task SelectElementAsync(SearchSetRow row) {
        if(_operations.IsDisposed) {
            return;
        }

        try {
            await _operations.RunAsync(() => {
                _searchSetsRevitService.SelectAndShowElement([row.Element]);
                return true;
            }, CancellationToken.None);
        } catch(OperationCanceledException) {
        } catch(ObjectDisposedException) {
        }
    }
}

internal sealed class SearchSetRow {
    public SearchSetRow(
        ElementModel element,
        string file,
        string category,
        long id,
        string familyName,
        string name) {
        Element = element;
        File = file;
        Category = category;
        Id = id;
        FamilyName = familyName;
        Name = name;
    }

    public ElementModel Element { get; }
    public string File { get; }
    public string Category { get; }
    public long Id { get; }
    public string FamilyName { get; }
    public string Name { get; }
}

using System;
using System.Collections.Generic;

namespace RevitClashDetective.ViewModels.SearchSet;

internal sealed class SearchSetPreviewData {
    public SearchSetPreviewData(
        IReadOnlyCollection<SearchSetRow> straightRows,
        IReadOnlyCollection<SearchSetRow> invertedRows) {
        StraightRows = straightRows ?? throw new ArgumentNullException(nameof(straightRows));
        InvertedRows = invertedRows ?? throw new ArgumentNullException(nameof(invertedRows));
    }

    public IReadOnlyCollection<SearchSetRow> StraightRows { get; }
    public IReadOnlyCollection<SearchSetRow> InvertedRows { get; }
}

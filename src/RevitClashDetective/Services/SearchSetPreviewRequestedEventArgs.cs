using System;
using RevitClashDetective.ViewModels.SearchSet;

namespace RevitClashDetective.Services;

internal sealed class SearchSetPreviewRequestedEventArgs : EventArgs {
    public SearchSetPreviewRequestedEventArgs(SearchSetPreviewPageViewModel preview) {
        Preview = preview;
    }

    public SearchSetPreviewPageViewModel Preview { get; }
}

using System;

namespace RevitClashDetective.ViewModels.SearchSet;

internal sealed class SaveProjectResult {
    public bool SaveSucceeded { get; set; }
    public SearchSetPreviewData PreviewData { get; set; }
    public Exception PreviewError { get; set; }
}

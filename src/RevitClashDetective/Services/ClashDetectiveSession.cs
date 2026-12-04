using System;
using System.Collections.Generic;

using RevitClashDetective.ViewModels.SearchSet;

namespace RevitClashDetective.Services;

internal class ClashDetectiveSession {
    public event EventHandler<ReportRequestedEventArgs> ReportRequested;
    public event EventHandler FiltersSaved;
    public event EventHandler<ReportsSavedEventArgs> ReportsSaved;
    public event EventHandler<SearchSetPreviewRequestedEventArgs> SearchSetPreviewRequested;
    public event EventHandler SearchSetsRequested;
    public event EventHandler ChecksRequested;

    public void RequestReport(string reportName) {
        ReportRequested?.Invoke(this, new ReportRequestedEventArgs(reportName));
    }

    public void NotifyFiltersSaved() {
        FiltersSaved?.Invoke(this, EventArgs.Empty);
    }

    public void NotifyReportsSaved(IReadOnlyList<string> reportNames) {
        ReportsSaved?.Invoke(this, new ReportsSavedEventArgs(reportNames));
    }

    public void RequestSearchSetPreview(SearchSetPreviewPageViewModel preview) {
        SearchSetPreviewRequested?.Invoke(this, new SearchSetPreviewRequestedEventArgs(preview));
    }

    public void RequestSearchSets() {
        SearchSetsRequested?.Invoke(this, EventArgs.Empty);
    }

    public void RequestChecks() {
        ChecksRequested?.Invoke(this, EventArgs.Empty);
    }
}

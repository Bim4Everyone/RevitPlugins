using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using RevitClashDetective.ViewModels.SearchSet;

namespace RevitClashDetective.Services;

internal class ClashDetectiveSession : IDisposable {
    private ModelessRevitOperations _operations;
    private int _disposed;

    public event EventHandler<ReportRequestedEventArgs> ReportRequested;
    public event EventHandler FiltersSaved;
    public event EventHandler<ReportsSavedEventArgs> ReportsSaved;
    public event EventHandler<SearchSetPreviewRequestedEventArgs> SearchSetPreviewRequested;
    public event EventHandler SearchSetsRequested;
    public event EventHandler ChecksRequested;

    public bool IsDisposed => _disposed != 0;

    public void RequestReport(string reportName) {
        if(IsDisposed) { return; }
        ReportRequested?.Invoke(this, new ReportRequestedEventArgs(reportName));
    }

    public void NotifyFiltersSaved() {
        if(IsDisposed) { return; }
        FiltersSaved?.Invoke(this, EventArgs.Empty);
    }

    public void NotifyReportsSaved(IReadOnlyList<string> reportNames) {
        if(IsDisposed) { return; }
        ReportsSaved?.Invoke(this, new ReportsSavedEventArgs(reportNames));
    }

    public void RequestSearchSetPreview(SearchSetsViewModel preview) {
        if(IsDisposed) { return; }
        SearchSetPreviewRequested?.Invoke(this, new SearchSetPreviewRequestedEventArgs(preview));
    }

    public void RequestSearchSets() {
        if(IsDisposed) { return; }
        SearchSetsRequested?.Invoke(this, EventArgs.Empty);
    }

    public void RequestChecks() {
        if(IsDisposed) { return; }
        ChecksRequested?.Invoke(this, EventArgs.Empty);
    }

    internal void OwnOperations(ModelessRevitOperations operations) {
        if(operations is null) {
            throw new ArgumentNullException(nameof(operations));
        }
        if(_operations is not null && !ReferenceEquals(_operations, operations)) {
            throw new InvalidOperationException("The session already owns a Revit operations adapter.");
        }
        _operations = operations;
    }

    public void Dispose() {
        if(Interlocked.Exchange(ref _disposed, 1) != 0) {
            return;
        }
        _operations?.Dispose();
    }
}

internal sealed class ReportRequestedEventArgs : EventArgs {
    public ReportRequestedEventArgs(string reportName) {
        ReportName = reportName;
    }

    public string ReportName { get; }
}

internal sealed class ReportsSavedEventArgs : EventArgs {
    public ReportsSavedEventArgs(IReadOnlyList<string> reportNames) {
        if(reportNames is null) {
            throw new ArgumentNullException(nameof(reportNames));
        }

        ReportNames = reportNames.ToArray();
    }

    public IReadOnlyList<string> ReportNames { get; }
}

internal sealed class SearchSetPreviewRequestedEventArgs : EventArgs {
    public SearchSetPreviewRequestedEventArgs(SearchSetsViewModel preview) {
        Preview = preview;
    }

    public SearchSetsViewModel Preview { get; }
}

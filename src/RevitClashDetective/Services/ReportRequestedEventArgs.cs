using System;

namespace RevitClashDetective.Services;

internal sealed class ReportRequestedEventArgs : EventArgs {
    public ReportRequestedEventArgs(string reportName) {
        ReportName = reportName;
    }

    public string ReportName { get; }
}

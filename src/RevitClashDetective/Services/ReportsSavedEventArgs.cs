using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitClashDetective.Services;

internal sealed class ReportsSavedEventArgs : EventArgs {
    public ReportsSavedEventArgs(IReadOnlyList<string> reportNames) {
        if(reportNames is null) {
            throw new ArgumentNullException(nameof(reportNames));
        }

        ReportNames = reportNames.ToArray();
    }

    public IReadOnlyList<string> ReportNames { get; }
}

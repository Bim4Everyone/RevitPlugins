using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitClashDetective.ViewModels.Checks;

internal sealed class ChecksInitializationData {
    public ChecksInitializationData(
        string documentName,
        IEnumerable<FileViewModel> files,
        IEnumerable<string> existingReportNames) {
        DocumentName = documentName ?? throw new ArgumentNullException(nameof(documentName));
        Files = files?.ToArray() ?? throw new ArgumentNullException(nameof(files));
        ExistingReportNames = new HashSet<string>(
            existingReportNames ?? throw new ArgumentNullException(nameof(existingReportNames)),
            StringComparer.CurrentCultureIgnoreCase);
    }

    public string DocumentName { get; }
    public IReadOnlyList<FileViewModel> Files { get; }
    public ISet<string> ExistingReportNames { get; }
}

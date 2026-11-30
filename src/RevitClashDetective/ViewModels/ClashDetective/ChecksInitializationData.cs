using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitClashDetective.ViewModels.ClashDetective;

internal sealed class ChecksInitializationData {
    public ChecksInitializationData(
        string documentName,
        IEnumerable<FileViewModel> files,
        IEnumerable<FilterProviderViewModel> providers,
        IEnumerable<string> existingReportNames) {
        DocumentName = documentName ?? throw new ArgumentNullException(nameof(documentName));
        Files = files?.ToArray() ?? throw new ArgumentNullException(nameof(files));
        Providers = providers?.ToArray() ?? throw new ArgumentNullException(nameof(providers));
        ExistingReportNames = new HashSet<string>(
            existingReportNames ?? throw new ArgumentNullException(nameof(existingReportNames)),
            StringComparer.CurrentCultureIgnoreCase);
    }

    public string DocumentName { get; }
    public IReadOnlyList<FileViewModel> Files { get; }
    public IReadOnlyList<FilterProviderViewModel> Providers { get; }
    public ISet<string> ExistingReportNames { get; }
}

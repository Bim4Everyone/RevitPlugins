using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace RevitClashDetective;

internal sealed class DocumentReferenceComparer : IEqualityComparer<Document> {
    public bool Equals(Document x, Document y) {
        return x?.Equals(y) ?? y is null;
    }

    public int GetHashCode(Document obj) {
        return obj?.GetHashCode() ?? 0;
    }
}

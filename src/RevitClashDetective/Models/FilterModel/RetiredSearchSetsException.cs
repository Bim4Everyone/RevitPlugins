using System;

namespace RevitClashDetective.Models.FilterModel;

internal sealed class RetiredSearchSetsException : InvalidOperationException {
    public RetiredSearchSetsException(string message) : base(message) { }
}

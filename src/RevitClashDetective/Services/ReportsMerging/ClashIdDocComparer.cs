using System;
using System.Collections.Generic;

using RevitClashDetective.Models.Clashes;
using RevitClashDetective.ViewModels.Navigator;

namespace RevitClashDetective.Services.ReportsMerging;

internal class ClashIdDocComparer : IEqualityComparer<ClashViewModel>, IComparer<ClashViewModel> {
    public bool Equals(ClashViewModel x, ClashViewModel y) {
        if(x is null || y is null) {
            return false;
        }
        if(ReferenceEquals(x, y)) {
            return true;
        }
        return ((x.Clash?.MainElement?.Equals(y.Clash?.MainElement) ?? false)
                && (x.Clash?.OtherElement?.Equals(y.Clash?.OtherElement) ?? false))
               || ((x.Clash?.MainElement?.Equals(y.Clash?.OtherElement) ?? false)
                   && (x.Clash?.OtherElement?.Equals(y.Clash?.MainElement) ?? false));
    }

    public int GetHashCode(ClashViewModel obj) {
        int hash = 632234130;
        hash = hash * -1378137596
               + (obj?.Clash?.MainElement?.GetHashCode() ?? 0)
               + (obj?.Clash?.OtherElement?.GetHashCode() ?? 0);
        return hash;
    }

    public int Compare(ClashViewModel x, ClashViewModel y) {
        if(ReferenceEquals(x, y)) {
            return 0;
        }

        if(x is null) {
            return -1;
        }

        if(y is null) {
            return 1;
        }

        var (xFirst, xSecond) = OrderElements(x);
        var (yFirst, ySecond) = OrderElements(y);
        int result = CompareElements(xFirst, yFirst);
        return result != 0
            ? result
            : CompareElements(xSecond, ySecond);
    }

    private (ElementModel First, ElementModel Second) OrderElements(ClashViewModel clash) {
        var first = clash.Clash?.MainElement;
        var second = clash.Clash?.OtherElement;
        return CompareElements(first, second) <= 0
            ? (first, second)
            : (second, first);
    }

    private int CompareElements(ElementModel x, ElementModel y) {
        if(ReferenceEquals(x, y)) {
            return 0;
        }

        if(x is null) {
            return -1;
        }

        if(y is null) {
            return 1;
        }

        int result = string.Compare(x.DocumentName, y.DocumentName, StringComparison.CurrentCultureIgnoreCase);
        if(result != 0) {
            return result;
        }

        result = x.Id.Compare(y.Id);
        return result != 0
            ? result
            : CompareTransformModel(x.TransformModel, y.TransformModel);
    }

    private int CompareTransformModel(TransformModel x, TransformModel y) {
        if(ReferenceEquals(x, y)) {
            return 0;
        }

        if(x is null) {
            return -1;
        }

        if(y is null) {
            return 1;
        }

        int result = CompareXYZModel(x.Origin, y.Origin);
        if(result != 0) {
            return result;
        }

        result = CompareXYZModel(x.BasisX, y.BasisX);
        if(result != 0) {
            return result;
        }

        result = CompareXYZModel(x.BasisY, y.BasisY);
        if(result != 0) {
            return result;
        }

        return CompareXYZModel(x.BasisZ, y.BasisZ);
    }

    private int CompareXYZModel(XYZModel x, XYZModel y) {
        if(ReferenceEquals(x, y)) {
            return 0;
        }

        if(x is null) {
            return -1;
        }

        if(y is null) {
            return 1;
        }

        int result = x.X.CompareTo(y.X);
        if(result != 0) {
            return result;
        }

        result = x.Y.CompareTo(y.Y);
        if(result != 0) {
            return result;
        }

        return x.Z.CompareTo(y.Z);
    }
}

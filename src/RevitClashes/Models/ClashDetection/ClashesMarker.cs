using System;
using System.Collections.Generic;
using System.Linq;
using RevitClashDetective.Models.Clashes;

namespace RevitClashDetective.Models.ClashDetection;

internal class ClashesMarker {
    public static IEnumerable<ClashModel> MarkSolvedClashes(
        ICollection<ClashModel> newClashes,
        ICollection<ClashModel> oldClashes) {
        foreach(var newClash in newClashes) {
            var oldClash = oldClashes.FirstOrDefault(item => item.Equals(newClash));
            if(oldClash != null) {
                newClash.ClashStatus = oldClash.ClashStatus;
                newClash.Name = string.IsNullOrWhiteSpace(oldClash.Name) ? newClash.Name : oldClash.Name;
                newClash.Comments = oldClash.Comments;
            }
            yield return newClash;
        }
    }
}

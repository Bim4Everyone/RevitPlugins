using Autodesk.Revit.DB;


namespace RevitRoomExtrusion.Models;
internal class FamilyLoadOptions : IFamilyLoadOptions {
    /// <inheritdoc />
    public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues) {
        overwriteParameterValues = false;
        return false;
    }

    /// <inheritdoc />
    public bool OnSharedFamilyFound(
        Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues) {
        source = FamilySource.Project;
        overwriteParameterValues = false;
        return true;
    }
}

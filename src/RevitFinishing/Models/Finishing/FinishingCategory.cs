using Autodesk.Revit.DB;

namespace RevitFinishing.Models.Finishing;
internal class FinishingCategory(BuiltInCategory category, string keyWord) {
    private const string _finishingMarker = "(О)";

    public static readonly FinishingCategory Walls = new(BuiltInCategory.OST_Walls, _finishingMarker);
    public static readonly FinishingCategory Floors = new(BuiltInCategory.OST_Floors, "(АР)");
    public static readonly FinishingCategory Ceilings = new(BuiltInCategory.OST_Ceilings, _finishingMarker);

    public BuiltInCategory Category { get; } = category;
    public string KeyWord { get; } = keyWord;
}

using Autodesk.Revit.DB;

using dosymep.SimpleServices;

namespace RevitFinishing.ViewModels;

internal class RoomLevelVM : SelectionElementVM {
    private const BuiltInParameter _levelParameter = BuiltInParameter.ROOM_LEVEL_ID;

    public RoomLevelVM(Element level, ILocalizationService localizationService)
        : base(level.Name, _levelParameter, localizationService) {
        Level = level;
    }

    public Element Level { get; }

    /// <summary>Сравнивает базовый уровень помещения с уровнем, выбранным в списке.</summary>
    public override ElementParameterFilter GetParameterFilter() {
        var rule = ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(_levelParameter), Level.Id);
        return new ElementParameterFilter(rule);
    }
}

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.SharedParams;
using dosymep.Revit;
using dosymep.SimpleServices;

namespace RevitRoomExtrusion.ViewModels;

internal class RoomErrorViewModel {
    public RoomErrorViewModel(Room room, ILocalizationService localizationService) {
        ElementId = room.Id;
        LevelName = room.Level?.Name;
        RoomName = room.GetParamValueOrDefault(BuiltInParameter.ROOM_NAME,
            localizationService.GetLocalizedString("RoomErrorViewModel.NoName"));
        string number = room.GetParamValueOrDefault(BuiltInParameter.ROOM_NUMBER,
            localizationService.GetLocalizedString("RoomErrorViewModel.NoNumber"));
        string prefix = room.GetParamValueOrDefault<string>(SharedParamsConfig.Instance.RoomGroupShortName);
        RoomNumber = string.IsNullOrEmpty(prefix) ? number : $"{prefix}-{number}";
    }

    public ElementId ElementId { get; }
    public string LevelName { get; }
    public string RoomName { get; }
    public string RoomNumber { get; }
}

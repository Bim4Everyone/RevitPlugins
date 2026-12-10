using System.Collections.Generic;

namespace RevitRoomExtrusion.ViewModels;

internal class WarningGroupViewModel(string caption, string description, IReadOnlyList<RoomErrorViewModel> rooms) {
    public string Caption { get; } = caption;
    public string Description { get; } = description;
    public IReadOnlyList<RoomErrorViewModel> Rooms { get; } = rooms;
}

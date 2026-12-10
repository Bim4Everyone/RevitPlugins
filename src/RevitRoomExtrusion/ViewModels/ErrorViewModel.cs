using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

using dosymep.SimpleServices;
using dosymep.WPF.Commands;

using RevitRoomExtrusion.Models;

namespace RevitRoomExtrusion.ViewModels;

internal class ErrorViewModel {
    private readonly ILocalizationService _localizationService;

    public ErrorViewModel(ILocalizationService localizationService, RoomSelectionHandler selection) {
        _localizationService = localizationService;
        ShowElementCommand = RelayCommand.Create<ElementId>(id => selection.Select([id]));
        SelectGroupCommand = RelayCommand.Create<WarningGroupViewModel>(group =>
            selection.Select(group.Rooms.Select(room => room.ElementId).ToList()));
    }

    public ICommand ShowElementCommand { get; }
    public ICommand SelectGroupCommand { get; }
    public IReadOnlyList<WarningGroupViewModel> Groups { get; private set; }

    /// <summary>Готовит снимок результатов для просмотра после завершения команды Revit.</summary>
    public void Load(IEnumerable<(Room Room, RoomWarning Warning)> warnings) {
        Groups = warnings.GroupBy(item => item.Warning)
            .Select(group => new WarningGroupViewModel(
                _localizationService.GetLocalizedString($"RoomErrorViewModel.{group.Key}"),
                _localizationService.GetLocalizedString($"RoomErrorViewModel.{group.Key}Description"),
                group.Select(item => new RoomErrorViewModel(item.Room, _localizationService)).ToList()))
            .ToList();
    }
}

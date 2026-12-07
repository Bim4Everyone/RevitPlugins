using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;

using dosymep.Revit;
using dosymep.SimpleServices;

namespace RevitRoomExtrusion.Models;

internal sealed class RoomSelectionHandler : IExternalEventHandler, IDisposable {
    private readonly Document _document;
    private readonly ExternalEvent _event;
    private readonly ILocalizationService _localizationService;
    private IReadOnlyCollection<ElementId> _ids = [];

    public RoomSelectionHandler(RevitRepository repository, ILocalizationService localizationService) {
        _document = repository.Document;
        _localizationService = localizationService;
        _event = ExternalEvent.Create(this);
    }

    /// <summary>Запрашивает выделение помещений из немодального отчёта.</summary>
    public void Select(IReadOnlyCollection<ElementId> ids) {
        _ids = ids;
        var result = _event.Raise();
        if(result != ExternalEventRequest.Accepted && result != ExternalEventRequest.Pending) {
            _ids = [];
            throw new InvalidOperationException(_localizationService.GetLocalizedString("ErrorWindow.SelectionFailed"));
        }
    }

    /// <inheritdoc />
    public void Execute(UIApplication app) {
        var uiDocument = app.ActiveUIDocument;
        if(_document.IsValidObject && uiDocument?.Document.Equals(_document) == true) {
            uiDocument.SetSelectedElements(_ids.Where(id => _document.GetElement(id) is Room).ToList());
        }
    }

    /// <inheritdoc />
    public string GetName() {
        return _localizationService.GetLocalizedString("ErrorWindow.SelectRooms");
    }

    /// <inheritdoc />
    public void Dispose() {
        _event.Dispose();
    }
}

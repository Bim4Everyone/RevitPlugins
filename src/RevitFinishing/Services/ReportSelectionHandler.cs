using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

using dosymep.Revit;
using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;

using RevitFinishing.Models;

namespace RevitFinishing.Services;

internal sealed class ReportSelectionHandler : BaseViewModel, IExternalEventHandler, IDisposable {
    private readonly Document _document;
    private readonly ExternalEvent _event;
    private readonly ILocalizationService _localizationService;
    private IReadOnlyCollection<string> _ids = [];
    private string _message;

    /// <summary>Связывает немодальный отчёт с открытым при расчёте документом.</summary>
    public ReportSelectionHandler(RevitRepository repository, ILocalizationService localizationService) {
        _document = repository.Document;
        _localizationService = localizationService;
        _event = ExternalEvent.Create(this);
    }

    public string Message {
        get => _message;
        private set => RaiseAndSetIfChanged(ref _message, value);
    }

    /// <summary>Запрашивает выделение последней выбранной строки или группы.</summary>
    public void Request(IReadOnlyCollection<string> ids) {
        _ids = ids;
        Message = string.Empty;
        var result = _event.Raise();
        if(result != ExternalEventRequest.Accepted && result != ExternalEventRequest.Pending) {
            _ids = [];
            Message = _localizationService.GetLocalizedString("ErrorsWindow.SelectionUnavailable");
        }
    }

    /// <inheritdoc/>
    public void Execute(UIApplication app) {
        var ids = _ids;
        _ids = [];
        var document = app.ActiveUIDocument;
        if(!_document.IsValidObject || document?.Document.Equals(_document) != true) {
            Message = _localizationService.GetLocalizedString("ErrorsWindow.ActivateDocument");
            return;
        }

        var available = ids
            .Select(id => _document.GetElement(id))
            .Where(element => element != null)
            .Select(element => element.Id)
            .ToList();
        if(available.Count > 0) {
            document.SetSelectedElements(available);
        } else {
            Message = _localizationService.GetLocalizedString("ErrorsWindow.SelectionUnavailable");
        }
    }

    /// <inheritdoc/>
    public string GetName() {
        return _localizationService.GetLocalizedString("ErrorsWindow.SelectAll");
    }

    /// <inheritdoc/>
    public void Dispose() {
        _ids = [];
        _event.Dispose();
    }
}

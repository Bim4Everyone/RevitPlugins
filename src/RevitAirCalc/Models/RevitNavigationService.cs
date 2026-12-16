using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitAirCalc.Models;

internal sealed class RevitNavigationService : IExternalEventHandler, IDisposable {
    private readonly Document _document;
    private readonly ExternalEvent _event;
    private long? _pendingId;
    private bool _closed;

    /// <summary>
    /// Создаёт внешнее событие показа элементов и запоминает документ отчёта.
    /// </summary>
    /// <param name="repository">Доступ к активному документу Revit.</param>
    public RevitNavigationService(RevitRepository repository) {
        _document = repository.Document;
        _event = ExternalEvent.Create(this);
    }

    /// <summary>
    /// Запоминает последний запрос показа и поднимает внешнее событие Revit.
    /// </summary>
    /// <param name="id">Числовой идентификатор элемента.</param>
    public void Show(long id) {
        if(!_closed) {
            _pendingId = id;
            _event.Raise();
        }
    }

    /// <summary>
    /// Показывает и выделяет запрошенный элемент, если активен документ отчёта.
    /// </summary>
    /// <param name="application">Контекст Revit, переданный внешнему событию.</param>
    public void Execute(UIApplication application) {
        long? pendingId = _pendingId;
        _pendingId = null;
        UIDocument? uiDocument = application.ActiveUIDocument;
        if(_closed || pendingId is not long id || uiDocument is null || !uiDocument.Document.Equals(_document)) {
            return;
        }

        ElementId elementId = ToElementId(id);
        if(_document.GetElement(elementId) is not null) {
            try {
                uiDocument.ShowElements(elementId);
                uiDocument.Selection.SetElementIds([elementId]);
            } catch(Autodesk.Revit.Exceptions.ApplicationException) {
                // Revit не может показать элемент в текущем виде или документе.
            }
        }
    }

    /// <summary>
    /// Возвращает имя внешнего события для Revit.
    /// </summary>
    /// <returns>Имя обработчика показа элемента.</returns>
    public string GetName() => nameof(RevitNavigationService);

    /// <summary>
    /// Преобразует числовой идентификатор в ElementId средствами целевой версии Revit.
    /// </summary>
    /// <param name="id">Числовой идентификатор элемента.</param>
    /// <returns>Идентификатор для вызовов Revit API.</returns>
    internal static ElementId ToElementId(long id) {
#if REVIT_2024_OR_GREATER
        return new ElementId(id);
#else
        return new ElementId(checked((int) id));
#endif
    }

    /// <summary>
    /// Сбрасывает ожидающий запрос и освобождает внешнее событие при закрытии отчёта.
    /// </summary>
    public void Dispose() {
        if(!_closed) {
            _closed = true;
            _pendingId = null;
            _event.Dispose();
        }
    }
}

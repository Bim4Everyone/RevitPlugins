using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

using RevitSpatialDiagnostics.Models;
using RevitSpatialDiagnostics.Services.Graphics;
using RevitSpatialDiagnostics.ViewModels;
using RevitSpatialDiagnostics.Views;

namespace RevitSpatialDiagnostics.Services;

/// <summary>Передаёт снимок при смене выбора. Преобразования камеры выполняет Revit.</summary>
internal sealed class PlanSession(
    RevitRepository repository,
    IDiagnosticsSource source,
    PlanNavigation navigation,
    PlanDisplay display) {
    private readonly RevitRepository _repository = repository;
    private readonly IDiagnosticsSource _source = source;
    private readonly PlanNavigation _navigation = navigation;
    private readonly PlanDisplay _display = display;
    private UIApplication? _application;
    private MainWindow? _window;
    private SpatialItem? _current;
    private readonly HashSet<ElementId> _changes = [];
    private bool _returning;
    private bool _reportedFailure;

    /// <summary>Устанавливает подписки внутри исходной команды после создания окна.</summary>
    public void Start(UIApplication application, MainWindow window) {
        _application = application;
        _window = window;
        _current = (window.DataContext as MainViewModel)?.Rooms.Current;
        application.Idling += OnIdling;
        application.ViewActivating += OnViewActivating;
        application.Application.DocumentClosing += OnDocumentClosing;
        application.Application.DocumentChanged += OnDocumentChanged;
    }

    /// <summary>Немедленно снимает графику. Отписка от событий Revit выполняется в следующем Idling.</summary>
    public void Stop() {
        _window = null;
        _display.Hide();
    }

    // Сброс выполняется на старом виде до активации следующего, в том числе по лупе.
    private void OnViewActivating(object sender, ViewActivatingEventArgs args) {
        if(_window?.DataContext is MainViewModel model) {
            model.DimPlan = false;
        }

        try {
            _display.Leave();
        } catch(Exception error) {
            // Следующий Idling повторит восстановление для исходного вида.
            Trace.TraceError(error.ToString());
        }
    }

    // Не оставляет слой на стартовом экране после закрытия последнего проекта.
    private void OnDocumentClosing(object sender, DocumentClosingEventArgs args) {
        if(_repository.Document.Equals(args.Document)) {
            _display.Hide();
        }
    }

    // События правок, отмены и повтора объединяются. Чтение границ откладывается до Idling.
    private void OnDocumentChanged(object sender, DocumentChangedEventArgs args) {
        if(_window != null && !_display.Halftone.IsChanging && _repository.Document.Equals(args.GetDocument())) {
            _changes.UnionWith(args.GetAddedElementIds());
            _changes.UnionWith(args.GetModifiedElementIds());
            _changes.UnionWith(args.GetDeletedElementIds());
        }
    }

    // Окно не выполняет запросы к Revit из обработчиков WPF.
    private void OnIdling(object sender, IdlingEventArgs args) {
        if(_window == null) {
            EndSession();
            return;
        }

        if(!_repository.Document.IsValidObject) {
            _window.Close();
            EndSession();
            return;
        }

        var model = (MainViewModel) _window.DataContext;
        try {
            Synchronize(model);
            if(_source.HasPending && _repository.IsActive) {
                args.SetRaiseWithoutDelay();
            }

            if(_display.Failed) {
                model.SetStatus("MainWindow.GraphicsError");
                _reportedFailure = true;
            } else if(_reportedFailure) {
                model.ClearGraphicsError();
                _reportedFailure = false;
            }
        } catch(Exception error) when(error is Autodesk.Revit.Exceptions.ApplicationException
                                      or InvalidOperationException or ArgumentException) {
            _display.Hide();
            Trace.TraceError(error.ToString());
            model.SetStatus("MainWindow.NavigationError");
        }
    }

    // Сначала обновляет таблицу, затем читает выбранную строку и запрос лупы из актуального раздела.
    private void Synchronize(MainViewModel model) {
        var section = GetContour(model.ActiveTab);
        var request = section?.TakeRequest();
        if(!_repository.IsActive) {
            model.DimPlan = false;
            _display.Halftone.Restore();
            _display.Show(null, null, null);
            model.SetStatus("MainWindow.WrongDocument");
            _current = null;
            _returning = true;
            return;
        }

        RefreshRooms(model, request != null);
        var previous = section;
        section = GetContour(model.ActiveTab);
        if(section != previous) {
            request = RenewRequest(previous, section, request);
        }

        var item = section?.Item;
        var room = item == null ? null : _repository.Document.GetElement(item.UniqueId) as Room;
        if(request != null && section != null && room != null) {
            Navigate(room, section, request, model);
        }

        Display(model, room, section);
    }

    // На вкладке может не быть активного помещения.
    private static ContourViewModel? GetContour(DiagnosticsTabViewModel tab) {
        return tab.Sections
            .OfType<ContourViewModel>()
            .FirstOrDefault();
    }

    // Между щелчком лупы и Idling стык мог исчезнуть. Восстанавливаем только сохранившуюся цель.
    private static PlanRequest? RenewRequest(
        ContourViewModel? previous,
        ContourViewModel? section,
        PlanRequest? request) {
        if(request == null || section == null || previous?.Item.UniqueId != section.Item.UniqueId
           || section.Item.IssueCount is null or 0) {
            return null;
        }

        if(request.Issue == null) {
            return request;
        }

        var next = section.Item.Issues?.FirstOrDefault(issue => issue.Number == request.Issue.Number);
        return next == null ? null : new PlanRequest(next, request.Choice);
    }

    // Не сбрасывает выбор, поиск и раскрытые разделы при обновлении соседнего помещения.
    private void RefreshRooms(MainViewModel model, bool navigating) {
        var rooms = model.Rooms;
        bool verify = _current != rooms.Current || navigating;
        var snapshot = _source.Refresh(rooms.Current?.UniqueId, _changes, verify);
        _changes.Clear();
        if(snapshot != null) {
            rooms.UpdateRooms(snapshot.Rooms);
        }

        if(verify || _returning || snapshot != null) {
            model.SetStatus(null);
        }

        _current = rooms.Current;
        _returning = false;
    }

    // При нескольких кандидатах окно запрашивает выбор до активации вида.
    private void Navigate(Room room, ContourViewModel section, PlanRequest request, MainViewModel model) {
        var choice = request.Choice;
        if(choice == null) {
            var plans = _navigation.GetPlans(room, section.Item, request);
            if(plans.Count > 1) {
                section.ShowPlans(plans);
                return;
            }

            choice = plans.FirstOrDefault();
        }

        if(choice == null || !_navigation.TryZoom(room, section.Item, request, choice)) {
            model.SetStatus("MainWindow.NoPlan");
        }
    }

    // Временные полутона доступны и при отсутствии выбранного помещения или его контура.
    private void Display(MainViewModel model, Room? room, ContourViewModel? section) {
        var plan = _repository.ActiveUiDocument.ActiveView as ViewPlan;
        if(plan?.ViewType != ViewType.FloorPlan || _window?.WindowState == WindowState.Minimized) {
            plan = null;
        }

        try {
            bool wasActive = _display.Halftone.IsActive;
            model.DimPlan = _display.Halftone.Synchronize(plan, model.DimPlan);
            if(!wasActive && model.DimPlan) {
                model.ClearDimError();
            }
        } catch(Exception error) {
            model.DimPlan = false;
            Trace.TraceError(error.ToString());
            model.SetStatus("MainWindow.DimError");
        }

        var item = plan != null && room != null && PlanNavigation.Matches(plan, room) ? section?.Item : null;
        _display.Show(plan, item, item == null ? null : section?.SelectedIssue);
    }

    // Удаляет сервер только из разрешённого контекста после закрытия немодального окна.
    private void EndSession() {
        if(_application == null) {
            return;
        }

        try {
            _display.Leave();
        } catch(Exception error) {
            Trace.TraceError(error.ToString());
            if(_display.Halftone.IsActive && _repository.Document.IsValidObject) {
                return;
            }
        }

        _application.Idling -= OnIdling;
        _application.ViewActivating -= OnViewActivating;
        _application.Application.DocumentClosing -= OnDocumentClosing;
        _application.Application.DocumentChanged -= OnDocumentChanged;
        _application = null;
        try {
            _display.Close();
        } catch(Exception error) {
            Trace.TraceError(error.ToString());
        }
    }
}

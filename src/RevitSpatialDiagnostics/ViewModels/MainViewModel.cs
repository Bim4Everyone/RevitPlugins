using System.Collections.Generic;
using System.Linq;

using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;

using RevitSpatialDiagnostics.Models;

namespace RevitSpatialDiagnostics.ViewModels;

/// <summary>Подготавливает вкладки одного немодального сеанса диагностики.</summary>
internal class MainViewModel : BaseViewModel {
    private readonly ILocalizationService _localization;
    private DiagnosticsTabViewModel _activeTab;
    private bool _dimPlan;
    private string _status = string.Empty;

    /// <summary>Создаёт вкладки со снимками объектов от зарегистрированного источника.</summary>
    public MainViewModel(DiagnosticsSnapshot source, ILocalizationService localization) {
        _localization = localization;
        Tabs = CreateTabs(source, localization);
        _activeTab = FindActiveTab(Tabs);
    }

    public IReadOnlyList<DiagnosticsTabViewModel> Tabs { get; }

    public DiagnosticsTabViewModel Rooms => Tabs[0];

    public bool DimPlan {
        get => _dimPlan;
        set => RaiseAndSetIfChanged(ref _dimPlan, value);
    }

    public string Status {
        get => _status;
        private set => RaiseAndSetIfChanged(ref _status, value);
    }

    public DiagnosticsTabViewModel ActiveTab {
        get => _activeTab;
        set => RaiseAndSetIfChanged(ref _activeTab, value);
    }

    /// <summary>Показывает сообщение сеанса на языке окна или очищает прежний статус.</summary>
    public void SetStatus(string? key) {
        Status = key == null ? string.Empty : _localization.GetLocalizedString(key);
    }

    /// <summary>Снимает сообщение предыдущей ошибки только после успешного повторного включения.</summary>
    public void ClearDimError() {
        if(Status == _localization.GetLocalizedString("MainWindow.DimError")) {
            Status = string.Empty;
        }
    }

    /// <summary>После восстановления графики оставляет более свежие сообщения о состоянии документа.</summary>
    public void ClearGraphicsError() {
        if(Status == _localization.GetLocalizedString("MainWindow.GraphicsError")) {
            Status = string.Empty;
        }
    }

    // Группирует зоны по схеме, а помещения — по исходному выделению.
    private static IReadOnlyList<DiagnosticsTabViewModel> CreateTabs(
        DiagnosticsSnapshot source,
        ILocalizationService localization) {
        var rooms = CreateRoomsTab(source, localization);
        var areas = new DiagnosticsTabViewModel(localization.GetLocalizedString("MainWindow.Areas"));
        var schemes = source
            .Areas
            .GroupBy(area => area.Scheme);
        foreach(var scheme in schemes) {
            var group = areas.AddGroup(scheme.Key, scheme);
            var selected = scheme.FirstOrDefault(area => area.IsSelectedInModel);
            if(selected != null && areas.Current == null) {
                group.IsExpanded = true;
                group.Selected = selected;
            }
        }

        return [rooms, areas];
    }

    // Открывает первую выделенную строку в порядке начальной сортировки.
    private static DiagnosticsTabViewModel CreateRoomsTab(
        DiagnosticsSnapshot source,
        ILocalizationService localization) {
        var rooms = source.Rooms;
        var tab = new DiagnosticsTabViewModel(localization.GetLocalizedString("MainWindow.Rooms"));
        var selected = rooms
            .Where(item => item.IsSelectedInModel)
            .ToList();
        if(selected.Count > 0) {
            string title = localization.GetLocalizedString("MainWindow.Selection");
            var group = tab.AddGroup(title, selected, isModelSelection: true);
            group.Selected = selected[0];
        }

        string key = selected.Count == 0 ? "MainWindow.Rooms" : "MainWindow.Others";
        tab.AddGroup(localization.GetLocalizedString(key), rooms.Where(item => !item.IsSelectedInModel));
        return tab;
    }

    // При отсутствии выделения открывает вкладку помещений без активной строки.
    private static DiagnosticsTabViewModel FindActiveTab(IReadOnlyList<DiagnosticsTabViewModel> tabs) {
        return tabs.FirstOrDefault(tab => tab.Current != null) ?? tabs[0];
    }
}

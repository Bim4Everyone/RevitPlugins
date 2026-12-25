using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

using Autodesk.Revit.DB;

using dosymep.Revit;
using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitFinishing.Models;
using RevitFinishing.Models.Finishing;
using RevitFinishing.Services;
using RevitFinishing.ViewModels.Notices;
using RevitFinishing.ViewModels.Selection;

namespace RevitFinishing.ViewModels;

/// <summary>
/// Основная ViewModel главного окна плагина.
/// </summary>
internal class MainViewModel : BaseViewModel {
    private readonly PluginConfig _pluginConfig;
    private readonly RevitRepository _revitRepository;
    private readonly ILocalizationService _localizationService;
    private readonly FinishingInProject _finishingInProject;
    private readonly ProjectValidationService _projectValidationService;
    private readonly RevitSettings _settings;
    private Phase _selectedPhase;
    private string _errorText;

    /// <summary>Подготавливает проект и восстанавливает выбор для сохранённой стадии.</summary>
    public MainViewModel(
        PluginConfig pluginConfig,
        RevitRepository revitRepository,
        ILocalizationService localizationService,
        FinishingInProject finishingInProject,
        ProjectValidationService projectValidationService) {
        _pluginConfig = pluginConfig;
        _revitRepository = revitRepository;
        _localizationService = localizationService;
        _finishingInProject = finishingInProject;
        _projectValidationService = projectValidationService;

        PrepareProject();
        _settings = LoadConfig();
        Phases = _revitRepository.GetPhases();
        SelectedPhase = GetInitialPhase();
        CalculateFinishingCommand = RelayCommand.Create(CalculateFinishing, CanCalculateFinishing);
    }

    public ICommand CalculateFinishingCommand { get; }
    public ErrorsViewModel Errors { get; } = new();
    public WarningsViewModel Warnings { get; } = new();
    public bool IsCalculated { get; private set; }
    public IList<Phase> Phases { get; }
    public SelectionColumnViewModel<RoomNameVM> RoomNames { get; } = new();
    public SelectionColumnViewModel<RoomDepartmentVM> RoomDepartments { get; } = new();
    public SelectionColumnViewModel<RoomLevelVM> RoomLevels { get; } = new();
    public SelectionColumnViewModel<FinishingTypeViewModel> FinishingTypes { get; } = new();

    public Phase SelectedPhase {
        get => _selectedPhase;
        set {
            if(value == null || value == _selectedPhase) {
                return;
            }

            RaiseAndSetIfChanged(ref _selectedPhase, value);
            LoadPhaseItems();
        }
    }

    public string ErrorText {
        get => _errorText;
        private set => RaiseAndSetIfChanged(ref _errorText, value);
    }

    // Подготавливает ключевую спецификацию и параметры до чтения элементов проекта.
    private void PrepareProject() {
        var loader = new ProjectSettingsLoader(_revitRepository.Application, _revitRepository.Document);
        loader.CopyKeySchedule();
        loader.CopyParameters();
    }

    // Читает настройки проекта без записи при открытии или отмене.
    private RevitSettings LoadConfig() {
        var document = _revitRepository.Document;
        return _pluginConfig.GetSettings(document) ?? _pluginConfig.AddSettings(document);
    }

    // Если сохранённая стадия недоступна, открывает последнюю стадию проекта.
    private Phase GetInitialPhase() {
        return Phases.FirstOrDefault(phase => phase.Name == _settings.Phase) ?? Phases.Last();
    }

    // Заполняет четыре колонки данными одной стадии. Новые типоразмеры включены по умолчанию.
    private void LoadPhaseItems() {
        bool restore = SelectedPhase.Name == _settings.Phase;
        var names = _revitRepository
            .GetParamStringValues(SelectedPhase, BuiltInParameter.ROOM_NAME)
            .Select(name => new RoomNameVM(name, BuiltInParameter.ROOM_NAME, _localizationService))
            .OrderBy(item => item.Name);
        RoomNames.SetItems(names, item => restore && _settings.RoomNames.Contains(item.Name));

        var departments = _revitRepository
            .GetParamStringValues(SelectedPhase, BuiltInParameter.ROOM_DEPARTMENT)
            .Select(name => new RoomDepartmentVM(name, BuiltInParameter.ROOM_DEPARTMENT, _localizationService))
            .OrderBy(item => item.Name);
        RoomDepartments.SetItems(departments, item => restore && _settings.RoomDepartments.Contains(item.Name));

        var levels = _revitRepository
            .GetRoomLevels(SelectedPhase)
            .Select(level => new RoomLevelVM(level, _localizationService))
            .OrderBy(item => item.Name);
        RoomLevels.SetItems(levels, item => restore && _settings.RoomLevels.Contains(item.Name));

        var types = _finishingInProject
            .LoadFinishingTypes(_revitRepository, SelectedPhase)
            .Select(type => new FinishingTypeViewModel(type))
            .OrderBy(item => item.Name);
        var excludedIds = new HashSet<string>(_settings.ExcludedFinishingTypeIds ?? []);
        FinishingTypes.SetItems(types, item => !restore || !excludedIds.Contains(item.UniqueId));
    }

    // Определяет принадлежность по всей стадии, а запись ограничивает выбранными помещениями и типоразмерами.
    private void CalculateFinishing() {
        SaveConfig();

        IList<ElementFilter> orFilters = [];
        AddRoomFilter(orFilters, RoomNames.SelectedItems);
        AddRoomFilter(orFilters, RoomDepartments.SelectedItems);
        AddRoomFilter(orFilters, RoomLevels.SelectedItems);

        var selectedRooms = _revitRepository.GetRoomsByFilters(SelectedPhase, orFilters);
        _finishingInProject.SelectTypes(FinishingTypes.SelectedItems.Select(item => item.TypeId));

        var keyErrors = _projectValidationService.CheckRoomKeys(selectedRooms, SelectedPhase);
        Errors.AddElements(keyErrors);
        Warnings.AddElements(_projectValidationService.CheckRoomBoundaries(_finishingInProject, SelectedPhase));
        Warnings.AddElements(_projectValidationService.CheckNumberParam(selectedRooms, SelectedPhase));
        Warnings.AddElements(_projectValidationService.CheckNameParam(selectedRooms, SelectedPhase));

        var phaseRooms = _revitRepository.GetPhaseRooms(SelectedPhase);
        var calculator = new FinishingCalculator(phaseRooms, selectedRooms, _finishingInProject);
        Warnings.AddElements(_projectValidationService.CheckFinishingWithoutRoom(calculator, SelectedPhase));
        var elements = calculator.FinishingElements;
        var schedule = _revitRepository.GetFinishingSchedule();
        Errors.AddElements(_projectValidationService.CheckRequiredParameters(selectedRooms, elements, schedule));
        Warnings.AddElements(_projectValidationService.CheckCustomFamilies(elements, SelectedPhase));
        if(keyErrors.ErrorElements.Count > 0) {
            return;
        }

        Errors.AddElements(_projectValidationService.CheckFinishingErrors(calculator, SelectedPhase));
        Warnings.AddElements(_projectValidationService.CheckUnusedFinishing(calculator, SelectedPhase, schedule));
        if(!Errors.HasItems && (elements.Any() || calculator.WithoutRoom.Count == 0)) {
            IsCalculated = WriteFinishing(calculator);
        }
    }

    // Записывает параметры только после прохождения блокирующих проверок.
    private bool WriteFinishing(FinishingCalculator calculator) {
        string transactionName = _localizationService.GetLocalizedString("MainWindow.TransactionName");
        using var transaction = _revitRepository.Document.StartTransaction(transactionName);
        foreach(var element in calculator.FinishingElements) {
            element.ClearFinishingParameters();
            element.UpdateFinishingParameters(calculator);
            element.UpdateCategoryParameters(calculator);
        }

        return transaction.Commit() == TransactionStatus.Committed;
    }

    // Для запуска нужны хотя бы один фильтр помещений и один типоразмер отделки.
    private bool CanCalculateFinishing() {
        if(RoomNames.Items.Count == 0) {
            ErrorText = _localizationService.GetLocalizedString("MainWindow.ErrorNoRooms");
            return false;
        }

        if(!RoomNames.SelectedItems.Any() && !RoomDepartments.SelectedItems.Any() && !RoomLevels.SelectedItems.Any()) {
            ErrorText = _localizationService.GetLocalizedString("MainWindow.ErrorNoSelection");
            return false;
        }

        if(!FinishingTypes.SelectedItems.Any()) {
            string key = FinishingTypes.Items.Count == 0
                ? "MainWindow.ErrorNoFinishing"
                : "MainWindow.ErrorNoFinishingSelected";
            ErrorText = _localizationService.GetLocalizedString(key);
            return false;
        }

        ErrorText = string.Empty;
        return true;
    }

    // Объединяет отмеченные значения одной колонки помещений по правилу ИЛИ.
    private static void AddRoomFilter(ICollection<ElementFilter> filters, IEnumerable<SelectionElementVM> items) {
        var rules = items
            .Select<SelectionElementVM, ElementFilter>(item => item.GetParameterFilter())
            .ToList();
        if(rules.Count > 0) {
            filters.Add(new LogicalOrFilter(rules));
        }
    }

    // Сохраняет выбор до проверок и транзакции. Для отделки запоминает только снятые отметки.
    private void SaveConfig() {
        _settings.Phase = SelectedPhase.Name;
        _settings.RoomNames = RoomNames.SelectedItems
            .Select(item => item.Name)
            .ToList();
        _settings.RoomDepartments = RoomDepartments.SelectedItems
            .Select(item => item.Name)
            .ToList();
        _settings.RoomLevels = RoomLevels.SelectedItems
            .Select(item => item.Name)
            .ToList();
        _settings.ExcludedFinishingTypeIds = FinishingTypes.Items
            .Where(item => !item.IsChecked)
            .Select(item => item.UniqueId)
            .ToList();

        _pluginConfig.SaveProjectConfig();
    }
}

using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.ProjectParams;
using dosymep.Bim4Everyone.SystemParams;
using dosymep.SimpleServices;

using RevitFinishing.Models;
using RevitFinishing.Models.Finishing;
using RevitFinishing.ViewModels.Notices;

namespace RevitFinishing.Services;
internal class ProjectValidationService {
    private readonly FinishingValidationService _finishingValidationService;
    private readonly ILocalizationService _localizationService;
    private readonly Document _document;

    /// <summary>Подготавливает проверки выбранного документа и сообщения отчёта.</summary>
    public ProjectValidationService(
        ILocalizationService localizationService,
        RevitRepository revitRepository,
        FinishingValidationService finishingValidationService) {
        _localizationService = localizationService;
        _finishingValidationService = finishingValidationService;
        _document = revitRepository.Document;
    }

    /// <summary>Проверяет ключ отделки у выбранных помещений до группировки.</summary>
    public ErrorsListViewModel CheckRoomKeys(IEnumerable<Room> rooms, Phase phase) {
        var key = ProjectParamsConfig.Instance.RoomFinishingType;
        var items = _finishingValidationService.CheckRoomsByKeyParameter(rooms, key, phase);
        return Group<ErrorsListViewModel>("NoKeyParam", items);
    }

    /// <summary>Собирает недостающие параметры по категориям и по ключевой спецификации.</summary>
    public ErrorsListViewModel CheckRequiredParameters(
        IEnumerable<Room> rooms,
        IEnumerable<FinishingElement> finishing,
        FinishingSchedule schedule) {
        var elements = finishing.Select(item => item.RevitElement);
        var categories = rooms
            .Cast<Element>()
            .Concat(elements)
            .GroupBy(element => element.Category.Name)
            .OrderBy(category => category.Key);
        var group = Group<ErrorsListViewModel>("MissingParameters", []);
        foreach(var category in categories) {
            AddMissingParameters(group, category);
        }

        string scheduleName = _localizationService.GetLocalizedString("ErrorsWindow.KeySchedule");
        foreach(var parameter in schedule.MissingParameters) {
            group.ErrorElements.Add(new MissingParameterViewModel(parameter.Name, scheduleName));
        }

        return group;
    }

    /// <summary>Проверяет согласованность типов отделки помещений одного экземпляра.</summary>
    public ErrorsListViewModel CheckFinishingErrors(FinishingCalculator calculator, Phase phase) {
        var items = _finishingValidationService.CheckFinishingByRoom(calculator.FinishingElements, phase);
        return Group<ErrorsListViewModel>("DifPhases", items);
    }

    /// <summary>Отмечает границы помещений без исключения экземпляров из расчёта.</summary>
    public WarningsListViewModel CheckRoomBoundaries(FinishingInProject finishing, Phase phase) {
        var items = _finishingValidationService.CheckFinishingByRoomBounding(finishing, phase);
        return Group<WarningsListViewModel>("NoBoundaries", items);
    }

    /// <summary>Показывает отделку, для которой не найдено помещение на всей стадии.</summary>
    public WarningsListViewModel CheckFinishingWithoutRoom(FinishingCalculator calculator, Phase phase) {
        var items = calculator.WithoutRoom
            .Select(element => new WarningElementViewModel(element, phase.Name, _localizationService));
        return Group<WarningsListViewModel>("NoRoom", items);
    }

    /// <summary>Возвращает помещения без номера.</summary>
    public WarningsListViewModel CheckNumberParam(IEnumerable<Room> rooms, Phase phase) {
        return CheckRoomParam(rooms, phase, BuiltInParameter.ROOM_NUMBER);
    }

    /// <summary>Возвращает помещения без имени.</summary>
    public WarningsListViewModel CheckNameParam(IEnumerable<Room> rooms, Phase phase) {
        return CheckRoomParam(rooms, phase, BuiltInParameter.ROOM_NAME);
    }

    /// <summary>Возвращает семейства с расчётными параметрами, требующими проверки.</summary>
    public WarningsListViewModel CheckCustomFamilies(IEnumerable<FinishingElement> finishingElements, Phase phase) {
        var items = finishingElements
            .Where(item => item.IsCustomFamily)
            .Select(item => new WarningElementViewModel(item.RevitElement, phase.Name, _localizationService));
        return Group<WarningsListViewModel>("CustomFamilies", items);
    }

    /// <summary>Сравнивает число типоразмеров по категориям с ключевой спецификацией.</summary>
    public WarningsListViewModel CheckUnusedFinishing(
        FinishingCalculator calculator,
        Phase phase,
        FinishingSchedule schedule) {
        var group = Group<WarningsListViewModel>("UnusedFinishingTypes", []);
        foreach(var key in schedule.Keys) {
            if(!calculator.RoomsByFinishingType.TryGetValue(key.Name, out var type)) {
                continue;
            }

            if(type.WallTypesNumber != key.NumberOfWalls) {
                AddScheduleKey(group, key, phase, "Walls");
            }
            if(type.FloorTypesNumber != key.NumberOfFloors) {
                AddScheduleKey(group, key, phase, "Floors");
            }
            if(type.BaseboardTypesNumber != key.NumberOfBaseboards) {
                AddScheduleKey(group, key, phase, "Baseboards");
            }
            if(type.CeilingTypesNumber != key.NumberOfCeilings) {
                AddScheduleKey(group, key, phase, "Ceilings");
            }
        }

        return group;
    }

    // Пустое значение допустимо. Для каждой пары параметра и категории достаточно одного отсутствия.
    private static void AddMissingParameters(ErrorsListViewModel group, IGrouping<string, Element> category) {
        foreach(var parameter in FinishingTypeParameters.All) {
            if(category.Any(element => !element.IsExistsParam(parameter))) {
                group.ErrorElements.Add(new MissingParameterViewModel(parameter.Name, category.Key));
            }
        }
    }

    // Добавляет строку с именем ключа и категорией отделки.
    private void AddScheduleKey(WarningsListViewModel group, KeyFinishingType key, Phase phase, string category) {
        string name = _localizationService.GetLocalizedString($"ErrorsWindow.{category}");
        group.ErrorElements.Add(new WarningScheduleKeyVM(key.Element, phase.Name, name, _localizationService));
    }

    // Уточняет заголовок группы именем проверяемого параметра.
    private WarningsListViewModel CheckRoomParam(IEnumerable<Room> rooms, Phase phase, BuiltInParameter parameter) {
        var param = SystemParamsConfig.Instance.CreateRevitParam(_document, parameter);
        var items = _finishingValidationService.CheckRoomsByParameter(rooms, param, phase);
        var group = Group<WarningsListViewModel>("NoParam", items);
        group.Description = $"{group.Description} \"{param.Name}\"";
        return group;
    }

    // Формирует заголовок и пояснение для одной существующей проверки.
    private T Group<T>(string key, IEnumerable<IWarningItemViewModel> rows) where T : NoticeListViewModel, new() {
        return new T {
            Description = _localizationService.GetLocalizedString($"ErrorsWindow.{key}"),
            Hint = _localizationService.GetLocalizedString($"ErrorsWindow.{key}Hint"),
            ErrorElements = rows.ToList()
        };
    }
}

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;
using dosymep.WPF.ViewModels;

using RevitEnumerateBySpline.Models;
using RevitEnumerateBySpline.Models.Interfaces;
using RevitEnumerateBySpline.Models.Settings;

namespace RevitEnumerateBySpline.ViewModels;

/// <summary>Настройки параметров зависимых помещений.</summary>
internal class ParkingSpaceParamSettingsViewModel : BaseViewModel {

    private ObservableCollection<ParamViewModel>? _dependentParams;
    private ParamViewModel? _selectedDependentParam;
    private ObservableCollection<ParamViewModel>? _dependentSearchParams;
    private ParamViewModel? _selectedDependentSearchParam;
    private string? _searchKey;
    private readonly IParamService _paramService;
    private readonly RevitRepository _revitRepository;

    /// <summary>Создаёт модель параметров зависимых помещений.</summary>
    public ParkingSpaceParamSettingsViewModel(IParamService paramService, RevitRepository revitRepository) {
        _paramService = paramService;
        _revitRepository = revitRepository;
    }

    public ObservableCollection<ParamViewModel>? DependentParams {
        get => _dependentParams;
        set => RaiseAndSetIfChanged(ref _dependentParams, value);
    }

    public ParamViewModel? SelectedDependentParam {
        get => _selectedDependentParam;
        set => RaiseAndSetIfChanged(ref _selectedDependentParam, value);
    }

    public ObservableCollection<ParamViewModel>? DependentSearchParams {
        get => _dependentSearchParams;
        set => RaiseAndSetIfChanged(ref _dependentSearchParams, value);
    }

    public ParamViewModel? SelectedDependentSearchParam {
        get => _selectedDependentSearchParam;
        set => RaiseAndSetIfChanged(ref _selectedDependentSearchParam, value);
    }

    public string? SearchKey {
        get => _searchKey;
        set => RaiseAndSetIfChanged(ref _searchKey, value);
    }

    /// <summary>Загружает параметры машино-мест в форму.</summary>
    /// <param name="settings">Сохранённые настройки проекта.</param>
    public void LoadView(ConfigSettings? settings) {
        var searchParams = _paramService.AllSpatialRevitParams.Where(param => param.StorageType == StorageType.String);
        DependentSearchParams = CreateParamViewModels(searchParams);
        SelectedDependentSearchParam = DependentSearchParams
            .FirstOrDefault(param => param.RevitParam?.Name == settings?.DependentSearchParam?.Name)
            ?? DependentSearchParams.FirstOrDefault();

        SearchKey = settings?.SearchKey;

        var writableParams = _paramService.AllSpatialRevitParams.Where(IsWritableTextParam);
        DependentParams = CreateParamViewModels(writableParams);
        SelectedDependentParam = DependentParams
            .FirstOrDefault(param => param.RevitParam?.Name == settings?.DependentParam?.Name)
            ?? DependentParams.FirstOrDefault();
    }

    // Проверяет возможность записи текста во все помещения документа.
    private bool IsWritableTextParam(RevitParam revitParam) {
        return _revitRepository.AllSpatialModels.All(room =>
            _paramService.TryGetParam(revitParam, room.SpatialElement, out var param)
            && param is { StorageType: StorageType.String, IsReadOnly: false });
    }

    // Создаёт элементы списка для выбора параметра.
    private static ObservableCollection<ParamViewModel> CreateParamViewModels(IEnumerable<RevitParam> parameters) {
        var items = parameters.Select(param => new ParamViewModel {
            Name = param.Name,
            RevitParam = param
        });
        return new ObservableCollection<ParamViewModel>(items);
    }
}

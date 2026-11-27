using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

using dosymep.SimpleServices;
using dosymep.WPF.Commands;
using dosymep.WPF.ViewModels;

using RevitClashDetective.Models;
using RevitClashDetective.Views.Navigator;

using Wpf.Ui;
using Wpf.Ui.Controls;

namespace RevitClashDetective.ViewModels.Navigator.ClashList;

/// <summary>
/// Вью модель отображения списка коллизий: столбцы, поиск, фильтр и группировка
/// </summary>
internal class ClashListViewModel : BaseViewModel {
    private readonly ILocalizationService _localization;
    private readonly IContentDialogService _contentDialogService;
    private readonly ClashPropertiesProvider _propertiesProvider;
    private readonly string[] _defaultColumnKeys = [
        nameof(IClashViewModel.ClashName),
        nameof(IClashViewModel.ClashStatus),
        nameof(IClashViewModel.Comments)
    ];
    private IReadOnlyList<ClashPropertyViewModel> _properties;

    public ClashListViewModel(
        ILocalizationService localization,
        IContentDialogService contentDialogService,
        ClashPropertiesProvider propertiesProvider,
        SettingsConfig settingsConfig) {
        if(settingsConfig is null) {
            throw new ArgumentNullException(nameof(settingsConfig));
        }

        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _contentDialogService = contentDialogService
            ?? throw new ArgumentNullException(nameof(contentDialogService));
        _propertiesProvider = propertiesProvider ?? throw new ArgumentNullException(nameof(propertiesProvider));
        VisibleColumnKeys = [.. _defaultColumnKeys];
        OpenColumnsDialogCommand = RelayCommand.CreateAsync(OpenColumnsDialogAsync);
        ResetProperties(settingsConfig.ParamNames);
    }

    public ICommand OpenColumnsDialogCommand { get; }

    /// <summary>
    /// Все свойства коллизий, доступные для столбцов, фильтра и группировки
    /// </summary>
    public IReadOnlyList<ClashPropertyViewModel> Properties {
        get => _properties;
        private set {
            RaiseAndSetIfChanged(ref _properties, value);
            RaisePropertyChanged(nameof(ElementParamProperties));
        }
    }

    public IReadOnlyList<ClashPropertyViewModel> ElementParamProperties =>
        Properties?.Where(p => p.IsElementParam).ToArray() ?? [];

    public ObservableCollection<string> VisibleColumnKeys { get; }

    /// <summary>
    /// Пересоздает свойства коллизий по новому списку дополнительных параметров
    /// и убирает настройки списка, которые ссылаются на удаленные параметры
    /// </summary>
    public void ResetProperties(string[] paramNames) {
        Properties = _propertiesProvider.GetProperties(paramNames);
        var keys = Properties.Select(p => p.Key).ToHashSet();
        foreach(string key in VisibleColumnKeys.Where(k => !keys.Contains(k)).ToArray()) {
            VisibleColumnKeys.Remove(key);
        }
    }

    private async Task OpenColumnsDialogAsync() {
        var vm = new ColumnsSelectionViewModel(Properties, VisibleColumnKeys);
        var result = await new ColumnsDialog(vm, _contentDialogService).ShowAsync();
        if(result == ContentDialogResult.Primary) {
            SetVisibleColumns(vm.GetSelectedKeys());
        } else if(result == ContentDialogResult.Secondary) {
            SetVisibleColumns(_defaultColumnKeys);
        }
    }

    private void SetVisibleColumns(ICollection<string> keys) {
        VisibleColumnKeys.Clear();
        foreach(string key in keys) {
            VisibleColumnKeys.Add(key);
        }
    }
}

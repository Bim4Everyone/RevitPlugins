using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;

using Autodesk.Revit.DB;

using dosymep.SimpleServices;
using dosymep.WPF.ViewModels;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Models.Settings;
using RevitLintelsManager.Services.Configuration;

namespace RevitLintelsManager.ViewModels;

internal class StructureTypeListViewModel : BaseViewModel {
    private readonly IReadOnlyList<StructureTypeViewModel> _rows;
    private HashSet<string> _excludedTypeIds = new(StringComparer.Ordinal);
    private string _searchText;

    /// <summary>Показывает доступные типы и восстанавливает их сохранённые отметки.</summary>
    public StructureTypeListViewModel(
        IEnumerable<StructureTypeSettings> savedTypes,
        IReadOnlyList<BuiltInCategory> categories,
        ILookup<(string Category, string FamilyName, string TypeName), StructureTypeSelection> catalog,
        ILocalizationService localization) {
        var savedKeys = savedTypes
            .Where(type => type is not null)
            .Select(type => type.GetKey())
            .ToHashSet();
        var candidates = catalog
            .Select(group => group
                .First()
                .Settings);
        var available = LintelManagerConfigResolver.ResolveStructureTypes(candidates, categories, catalog)
            .Where(type => type.Resolution == StructureTypeResolution.Resolved);

        _rows = available
            .Select(type => CreateRow(type, savedKeys.Contains(type.Settings.GetKey()), localization))
            .ToArray();
        foreach(var row in _rows) {
            row.PropertyChanged += OnRowChanged;
        }

        FilteredTypes = new ListCollectionView(
            _rows
                .OrderByDescending(row => row.IsChecked)
                .ThenBy(row => row.Selection.Settings.TypeName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray()) { Filter = MatchesFilter };
    }

    public ICollectionView FilteredTypes { get; }

    public string SearchText {
        get => _searchText;
        set {
            if(_searchText == value) {
                return;
            }

            RaiseAndSetIfChanged(ref _searchText, value);
            FilteredTypes.Refresh();
        }
    }

    public event Action<StructureTypeViewModel> SelectionChanged;

    /// <summary>Скрывает указанные типы и снимает их отметки.</summary>
    public void ExcludeTypes(IEnumerable<StructureTypeSelection> types) {
        var excludedIds = types
            .Select(type => type.UniqueId)
            .ToHashSet(StringComparer.Ordinal);
        if(_excludedTypeIds.SetEquals(excludedIds)) {
            return;
        }

        _excludedTypeIds = excludedIds;
        foreach(var row in _rows
                    .Where(row => row.IsChecked && _excludedTypeIds.Contains(row.Selection.UniqueId))) {
            row.IsChecked = false;
        }

        FilteredTypes.Refresh();
    }

    /// <summary>Возвращает отмеченные типы независимо от поискового фильтра.</summary>
    public IEnumerable<StructureTypeSelection> GetSelectedTypes() {
        return _rows
            .Where(row => row.IsChecked)
            .Select(row => row.Selection);
    }

    // Совмещает исключение типов с поиском по подписи строки.
    private bool MatchesFilter(object item) {
        var row = (StructureTypeViewModel) item;
        string search = _searchText?.Trim();
        return !_excludedTypeIds.Contains(row.Selection.UniqueId)
               && (string.IsNullOrEmpty(search)
                   || row.Name.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0);
    }

    // Формирует подпись по типу, семейству и категории для различения одноимённых строк.
    private static StructureTypeViewModel CreateRow(
        StructureTypeSelection type,
        bool isChecked,
        ILocalizationService localization) {
        string category = type.Settings.Category switch {
            nameof(BuiltInCategory.OST_Walls)
                or nameof(BuiltInCategory.OST_Floors)
                or nameof(BuiltInCategory.OST_StructuralFraming)
                or nameof(BuiltInCategory.OST_StructuralColumns)
                or nameof(BuiltInCategory.OST_StructuralFoundation) =>
                localization.GetLocalizedString("General.Category." + type.Settings.Category),
            _ => type.Settings.Category
        };
        string name = string.IsNullOrWhiteSpace(type.DisplayFamilyName)
            ? type.Settings.TypeName
            : localization.GetLocalizedString(
                "General.StructureTypeLabel",
                type.DisplayFamilyName,
                type.Settings.TypeName);
        return new StructureTypeViewModel(type, category, name, isChecked);
    }

    // Передаёт изменение отметки подписчикам редактора.
    private void OnRowChanged(object sender, PropertyChangedEventArgs args) {
        if(args.PropertyName == nameof(StructureTypeViewModel.IsChecked)) {
            SelectionChanged?.Invoke((StructureTypeViewModel) sender);
        }
    }
}

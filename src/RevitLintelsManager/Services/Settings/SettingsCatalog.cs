using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Revit;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Models.Settings;
using RevitLintelsManager.Services.Revit;

namespace RevitLintelsManager.Services.Settings;

/// <summary>Каталоги семейств, стен, стадий и типов конструкций для настройки проекта.</summary>
internal sealed class SettingsCatalog(
    RevitRepository source,
    PluginConfig.SystemPluginConfig systemPluginConfig,
    IParamService paramService) : ISettingsCatalog {
    private IEnumerable<RevitFamily> _lintelFamilies;
    private IEnumerable<RevitFamily> _openingFamilies;
    private IReadOnlyList<StructureTypeSelection> _structureTypes;
    private IEnumerable<WallType> _wallTypes;
    private Document _document => source.Document;

    public string ProjectTitle => _document.Title;

    public IEnumerable<string> PhaseNames =>
        _document.Phases
            .Cast<Phase>()
            .Select(phase => phase.Name);

    /// <inheritdoc />
    public ConfigElementKey GetPhaseKey(ElementId id) {
        var phase = _document.GetElement(id);
        return new ConfigElementKey(phase.UniqueId, phase.Name);
    }

    public IEnumerable<RevitFamily> LintelFamilies => _lintelFamilies ??= GetLintelFamilies();
    public IEnumerable<RevitFamily> OpeningFamilies => _openingFamilies ??= GetOpeningFamilies(null);
    public IEnumerable<WallType> WallTypes => _wallTypes ??= GetWallTypes();

    /// <inheritdoc />
    public IEnumerable<RevitFamily> GetOpeningFamilies(ISet<string> names) {
        if(names?.Count == 0) {
            return [];
        }

        string widthName = PluginConfig.SystemPluginConfig.OpeningWidthParamName;
        return GetRevitFamilies(
                systemPluginConfig.DefaultOpeningCats
                    .ToList())
            .Where(family => names is null || names.Contains(family.Family.Name))
            .Where(family => paramService.HasOpeningWidthParameter(family, widthName))
            .ToArray();
    }

    /// <inheritdoc />
    public ElementId ResolvePhaseId(string name) {
        var phases = _document.Phases
            .Cast<Phase>()
            .ToArray();
        return (phases
                    .FirstOrDefault(phase => phase.Name == name)
                ?? phases
                    .LastOrDefault())?.Id;
    }

    /// <summary>Читает ключи типов согласованных категорий в исходном документе.</summary>
    public IReadOnlyList<StructureTypeSelection> GetStructureTypes() {
        return _structureTypes ??= ReadStructureTypes();
    }

    /// <summary>Освобождает API-каталоги этапа старта перед немодальной работой.</summary>
    public void ReleaseCatalogs() {
        _lintelFamilies = null;
        _openingFamilies = null;
        _wallTypes = null;
        _structureTypes = null;
    }

    // Собирает категории конструкций и сохраняет ключи их типоразмеров.
    private IReadOnlyList<StructureTypeSelection> ReadStructureTypes() {
        var categories = systemPluginConfig.ReinforcedConcreteCategories
            .Union(systemPluginConfig.SteelCategories);
        using var filter = new ElementMulticategoryFilter(
            categories
                .ToList());
        using var collector = new FilteredElementCollector(_document);
        return collector.WherePasses(filter)
            .WhereElementIsElementType()
            .Cast<ElementType>()
            .Where(type => type.Category is not null)
            .Select(type => (Type: type, Category: type.Category.GetBuiltInCategory()))
            .Where(item => item.Category != BuiltInCategory.OST_Walls || item.Type is WallType)
            .Where(item => item.Type is not FamilySymbol symbol || symbol.Family is not null)
            .Select(item => new StructureTypeSelection(
                new StructureTypeSettings(
                    item.Category.ToString(),
                    (item.Type as FamilySymbol)?.Family.Name,
                    item.Type.Name),
                StructureTypeResolution.Resolved,
                item.Type.UniqueId,
                item.Type.FamilyName))
            .ToList()
            .AsReadOnly();
    }

    // Получает каталог семейств перемычек.
    private IEnumerable<RevitFamily> GetLintelFamilies() {
        return GetRevitFamilies(
            systemPluginConfig.DefaultLintelCats
                .ToList());
    }

    // Читает заданный класс элементов только из допустимых категорий.
    private T[] ReadFamilyElements<T>(IList<BuiltInCategory> categories) where T : Element {
        using var filter = new ElementMulticategoryFilter(categories);
        using var collector = new FilteredElementCollector(_document);
        return collector.WherePasses(filter)
            .OfClass(typeof(T))
            .Cast<T>()
            .ToArray();
    }

    // Материализует каталог семейств с отложенным чтением параметров.
    private IEnumerable<RevitFamily> GetRevitFamilies(IList<BuiltInCategory> categories) {
        var symbols = ReadFamilyElements<FamilySymbol>(categories)
            .Where(symbol => symbol.Family is not null);

        var instancesByFamilyId = ReadFamilyElements<FamilyInstance>(categories)
            .Where(instance => instance.Symbol?.Family is not null)
            .GroupBy(instance => instance.Symbol.Family.Id)
            .ToDictionary(
                group => group.Key,
                group => group
                    .First());

        return symbols
            .GroupBy(symbol => symbol.Family.Id)
            .Select(group => {
                var firstSymbol = group
                    .First();
                instancesByFamilyId.TryGetValue(group.Key, out var firstInstance);

                return new RevitFamily(
                    firstSymbol.Family,
                    group
                        .ToList(),
                    () => paramService.CreateRevitParams(_document, firstSymbol, firstInstance)) {
                    SampleInstance = firstInstance
                };
            })
            .ToArray();
    }

    // Читает типы стен для назначения правил и проверки настроек.
    private WallType[] GetWallTypes() {
        using var collector = new FilteredElementCollector(_document);
        return collector.OfClass(typeof(WallType))
            .Cast<WallType>()
            .ToArray();
    }
}

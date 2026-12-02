using System;
using System.Collections.Generic;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.ProjectConfigs;

using pyRevitLabs.Json;

using RevitLintelsManager.Models.Settings;

namespace RevitLintelsManager.Models.Configs;

/// <summary>
/// Класс конфигурации плагина.
/// </summary>
internal class PluginConfig : ProjectConfig<RevitSettings> {
    [JsonIgnore]
    public override string ProjectConfigPath { get; set; }
    
    [JsonIgnore]
    public override IConfigSerializer Serializer { get; set; }
    
    /// <summary>Загружает проектную конфигурацию через платформенный сериализатор.</summary>
    public static PluginConfig GetPluginConfig(IConfigSerializer configSerializer) {
        return new ProjectConfigBuilder()
            .SetSerializer(configSerializer)
            .SetPluginName(nameof(RevitLintelsManager))
            .SetRevitVersion(ModuleEnvironment.RevitVersion)
            .SetProjectConfigName(nameof(PluginConfig) + ".json")
            .Build<PluginConfig>();
    }
}

internal class RevitSettings : ProjectSettings {
    public override string ProjectName { get; set; }
    public LintelManagerSettings LintelManagerSettings { get; set; }
}

public class SystemPluginConfig {
    internal const string _expanderPartName = "PART_Expander";
    internal const string _managerSessionKey = "BIM4Everyone.RevitLintelsManager.Session";
    internal const string _managerViewTransactionName = "Подготовка 3D-вида менеджера перемычек";
    internal const string _managerViewOwnerField = "RevitUsername";
    internal const string _managerViewIdField = "ViewUniqueId";
    internal static readonly Guid _managerViewSchemaId = new("2ad1c331-0d63-452b-9f38-df4082f11b49");
    internal const int _widthRangeStepMm = 1000;
    internal const int _maximumIncrementalChanges = 128;
    internal const double _directionEpsilon = 1e-9;
    internal const string _managerViewSchemaName = "RevitLintelsManagerView";

    internal const double _defaultMatchAlignmentMm = 10;
    internal const double _defaultMatchSearchMm = 200;
    internal const double _matchAngleToleranceDegrees = 0.1;
    internal const double _calculationPositionToleranceMm = 1;
    internal const double _calculationLengthToleranceMm = 1;
    internal const double _adjoiningWallGapLimitMm = 50;

    // Восемь шагов double около единицы для компенсации округления при вычитании координат и переводе единиц.
    internal const double _coordinateRoundoffFactor = 1.7763568394002505e-15;
    internal const double _geometryLengthEpsilonMm = 0.001;

    // Предельный зазор совпадающих центральных плоскостей перед NewAlignment (в футах).
    internal const double _lockCoincidenceToleranceFeet = 1e-9;

    // Компенсация округления при сравнении отклонения с включительной границей.
    internal const double _matchRoundoffMm = 1e-8;
    internal const double _matchRoundoffDegrees = 1e-10;

    // Коллекция категорий допустимых семейств перемычек
    public readonly IEnumerable<BuiltInCategory> DefaultLintelCats = [
        BuiltInCategory.OST_GenericModel
    ];
    
    // Коллекция категорий допустимых семейств, над которыми могут устанавливаться перемычки
    public readonly IEnumerable<BuiltInCategory> DefaultOpeningCats = [
        BuiltInCategory.OST_Doors,    
        BuiltInCategory.OST_Windows
    ];

    public IReadOnlyList<BuiltInCategory> ReinforcedConcreteCategories { get; } = Array.AsReadOnly([
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_Floors,
        BuiltInCategory.OST_StructuralFraming,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_StructuralFoundation
    ]);

    public IReadOnlyList<BuiltInCategory> SteelCategories { get; } = Array.AsReadOnly([
        BuiltInCategory.OST_StructuralFraming,
        BuiltInCategory.OST_StructuralColumns
    ]);

    public double DefaultMinimalBearingMm => 70;
    public double DefaultMaximumCornerDistanceMm => 200;
    public string DefaultLintelFamilyName  => "ОбщМд_Перемычка";
    public string LintelWidthParamName  => "Ширина проема";
    public string LintelThicknessParamName  => "Толщина стены";
    public string LintelRightOffsetParamName  => "Опирание справа";
    public string LintelLeftOffsetParamName  => "Опирание слева";
    public string LintelRightCornerParamName  => "Уголок справа";
    public string LintelLeftCornerParamName  => "Уголок слева";
    public string LintelRightWeldingParamName  => "Крепление на металл справа";
    public string LintelLeftWeldingParamName  => "Крепление на металл слева";
    
    public IEnumerable<string> DefaultOpeningFamilyNames  => [
        "Двр_Двр_Однп", 
        "Двр_Двр_Двуп",
        "Двр_Про_Проем",
        "Двр_Люк_Ревизия",
        "Окн_Окн_1",
        "Окн_Окн_2",
        "Окн_Окн_3",
        "Окн_Окн_4",
        "Окн_Отв_Прямоуг_Стена",
        "Окн_Вит_Проем"
    ];
    
    public IEnumerable<string> DefaultConcreteNames  => [
        "(К)", 
        "(ЖБ)",
        "(КР)",
        "НсщКлн_Прямоуг",
        "Н\u0063щКлн_Прямоуг",
        "Несущие фундаменты",
        "Капитель",
        "Фундамент",
    ];
    
    public IEnumerable<string> DefaultMetalNames  => [
        "НсщКлн_Стойка"
    ];
    
    public string OpeningWidthParamName  => LabelUtils.GetLabelFor(BuiltInParameter.FAMILY_WIDTH_PARAM);
    public string DefaultLintelConfigRuleName  => "A101";
    public string DefaultLintelFixParamName  => "ФОП_Фиксация решения";
    public double DefaultMinimalHeightAboveLintelMm  => 100;
    public string DefaultRuleFolderName  => "Rules";
    public string DefaultSettingFolderName  => "dosymep";
    public string DefaultSettingPath => @"D:\!Test\W\Проектный институт\Отд.стандарт.BIM и RD\BIM-Ресурсы\5-Надстройки\Bim4Everyone\A101\";
    public double DefaultMinWidthMm => 400;
    public double DefaultMaxWidthMm => 900;
    public double DefaultWallSupportMm => 250;
    public double NavigationSectionBoxMarginMm => 300;
    public BuiltInCategory ManagerViewSectionBoxCategory => BuiltInCategory.OST_SectionBox;
    public BuiltInCategory ManagerViewWallCategory => BuiltInCategory.OST_Walls;
    public int ManagerViewWallTransparency => 40;
    public DisplayStyle ManagerViewDisplayStyle => DisplayStyle.Shading;
    public ViewDetailLevel ManagerViewDetailLevel => ViewDetailLevel.Fine;
    public string DefaultLintelType => String.Empty;
}

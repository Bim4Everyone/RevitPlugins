using Autodesk.Revit.DB;

using dosymep.SimpleServices;

namespace RevitFinishing.ViewModels.Notices;

internal class WarningScheduleKeyVM : IWarningItemViewModel {
    /// <summary>Сохраняет данные ключа спецификации без привязки к выделению на виде.</summary>
    public WarningScheduleKeyVM(
        Element element,
        string phaseName,
        string categoryInfo,
        ILocalizationService localizationService) {
        ElementName = element.Name;
        PhaseName = phaseName;
        CategoryInfo = categoryInfo;
        ElementIdInfo = localizationService.GetLocalizedString("ErrorsWindow.WithoutId");
        LevelName = localizationService.GetLocalizedString("ErrorsWindow.WithoutLevel");
    }

    public string UniqueId => null;
    public string ElementIdInfo { get; }
    public string ElementName { get; }
    public string CategoryInfo { get; }
    public string PhaseName { get; }
    public string LevelName { get; }
}

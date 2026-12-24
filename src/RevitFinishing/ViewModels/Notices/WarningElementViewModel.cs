using Autodesk.Revit.DB;

using dosymep.SimpleServices;

namespace RevitFinishing.ViewModels.Notices;

internal class WarningElementViewModel : IWarningItemViewModel {
    /// <summary>Сохраняет значения строки до выхода из контекста команды Revit.</summary>
    public WarningElementViewModel(Element element, string phaseName, ILocalizationService localizationService) {
        UniqueId = element.UniqueId;
        ElementIdInfo = element.Id.ToString();
        ElementName = element.Name;
        CategoryInfo = element.Category?.Name;
        PhaseName = phaseName;
        LevelName = GetLevelName(element, localizationService);
    }

    public string UniqueId { get; }
    public string ElementIdInfo { get; }
    public string ElementName { get; }
    public string CategoryInfo { get; }
    public string PhaseName { get; }
    public string LevelName { get; }

    // Получает имя уровня, пока исходный документ доступен.
    private static string GetLevelName(Element element, ILocalizationService localizationService) {
        var levelId = element.LevelId;
        string name = levelId == ElementId.InvalidElementId ? null : element.Document.GetElement(levelId)?.Name;
        return name ?? localizationService.GetLocalizedString("ErrorsWindow.WithoutLevel");
    }
}

namespace RevitFinishing.ViewModels.Notices;

internal class MissingParameterViewModel(string parameterName, string category) : IWarningItemViewModel {
    public string ElementName { get; } = parameterName;
    public string CategoryInfo { get; } = category;
    public string UniqueId => null;
    public string ElementIdInfo => null;
    public string PhaseName => null;
    public string LevelName => null;
}

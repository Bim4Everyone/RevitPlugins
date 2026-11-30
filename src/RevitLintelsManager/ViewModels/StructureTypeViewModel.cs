using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.ViewModels;

internal class StructureTypeViewModel(StructureTypeSelection selection, string categoryName, string typeLabel)
    : ItemCheckViewModel {
    public StructureTypeSelection Selection { get; } = selection;
    public string CategoryName { get; } = categoryName;
    public string TypeLabel { get; } = typeLabel;
}

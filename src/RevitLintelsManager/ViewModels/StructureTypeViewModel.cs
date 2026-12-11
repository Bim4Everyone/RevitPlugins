using RevitLintelsManager.Models.Configs;

namespace RevitLintelsManager.ViewModels;

internal class StructureTypeViewModel(
    StructureTypeSelection selection,
    string categoryName,
    string typeLabel,
    bool isChecked) : ItemCheckViewModel($"{categoryName} {typeLabel}", isChecked) {
    public StructureTypeSelection Selection { get; } = selection;
    public string CategoryName { get; } = categoryName;
    public string TypeLabel { get; } = typeLabel;
}

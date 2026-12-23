using System.Linq;
using System.Windows.Input;

using dosymep.WPF.Commands;

using RevitFinishing.Services;

namespace RevitFinishing.ViewModels.Notices;

internal class ReportViewModel {
    /// <summary>Соединяет разделы отчёта с выделением строк и групп в исходном документе.</summary>
    public ReportViewModel(
        ErrorsViewModel errors,
        WarningsViewModel warnings,
        bool isCalculated,
        ReportSelectionHandler selection) {
        Errors = errors;
        Warnings = warnings;
        IsCalculated = isCalculated;
        Selection = selection;
        SelectItemCommand = RelayCommand.Create<IWarningItemViewModel>(SelectItem, CanSelectItem);
        SelectGroupCommand = RelayCommand.Create<NoticeListViewModel>(SelectGroup, CanSelectGroup);
    }

    public ErrorsViewModel Errors { get; }
    public WarningsViewModel Warnings { get; }
    public bool IsCalculated { get; }
    public ReportSelectionHandler Selection { get; }
    public ICommand SelectItemCommand { get; }
    public ICommand SelectGroupCommand { get; }

    // Строки ключей спецификации нельзя выделить на виде.
    private static bool CanSelectItem(IWarningItemViewModel item) {
        return item?.UniqueId != null;
    }

    // Проверяет наличие доступных для выделения экземпляров.
    private static bool CanSelectGroup(NoticeListViewModel group) {
        return group?.ErrorElements.Any(CanSelectItem) == true;
    }

    // Передаёт идентификатор строки обработчику Revit.
    private void SelectItem(IWarningItemViewModel item) {
        Selection.Request([item.UniqueId]);
    }

    // Передаёт уникальные идентификаторы всех доступных строк группы.
    private void SelectGroup(NoticeListViewModel group) {
        var ids = group.ErrorElements
            .Where(CanSelectItem)
            .Select(item => item.UniqueId)
            .Distinct()
            .ToList();
        Selection.Request(ids);
    }
}

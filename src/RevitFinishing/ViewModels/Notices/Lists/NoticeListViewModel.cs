using System.Collections.Generic;

namespace RevitFinishing.ViewModels.Notices;

internal abstract class NoticeListViewModel {
    public abstract bool IsError { get; }
    public string Description { get; set; }
    public string Hint { get; set; }
    public IList<IWarningItemViewModel> ErrorElements { get; set; } = [];
}

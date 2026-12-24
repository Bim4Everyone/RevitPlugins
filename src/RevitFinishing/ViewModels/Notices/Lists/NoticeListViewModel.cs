using System.Collections.Generic;

namespace RevitFinishing.ViewModels.Notices;

internal abstract class NoticeListViewModel {
    public abstract bool IsError { get; }
    public bool IsParameterList => ErrorElements.Count > 0 && ErrorElements[0] is MissingParameterViewModel;
    public bool ShowSelection => !IsParameterList;
    public string Description { get; set; }
    public string Hint { get; set; }
    public IList<IWarningItemViewModel> ErrorElements { get; set; } = [];
}

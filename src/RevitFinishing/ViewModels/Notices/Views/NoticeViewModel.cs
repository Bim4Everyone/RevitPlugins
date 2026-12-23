using System.Collections.Generic;
using System.Linq;

namespace RevitFinishing.ViewModels.Notices;

internal abstract class NoticeViewModel<T> where T : NoticeListViewModel {
    private readonly List<T> _groups = [];

    public IReadOnlyList<T> Groups => _groups;
    public bool HasItems => _groups.Count > 0;
    public int Count => _groups.Sum(group => group.ErrorElements.Count);

    /// <summary>Добавляет непустую группу в раздел соответствующего уровня.</summary>
    public void AddElements(T group) {
        if(group.ErrorElements.Count > 0) {
            _groups.Add(group);
        }
    }
}

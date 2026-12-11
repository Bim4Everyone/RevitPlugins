using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace RevitLintelsManager.ViewModels;

internal sealed class VisibleRowCollection : ObservableCollection<ManagerRowViewModel> {
    /// <summary>Выполняет массовое обновление одним поддерживаемым WPF событием.</summary>
    public void ReplaceRows(IReadOnlyList<ManagerRowViewModel> rows) {
        CheckReentrancy();
        bool countChanged = Count != rows.Count;
        Items.Clear();
        foreach(var row in rows) {
            Items.Add(row);
        }

        if(countChanged) {
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        }

        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}

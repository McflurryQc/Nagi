using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;

namespace Nagi.Core
{
    public sealed class HintList : ObservableCollection<object>
    {
        public void ReplaceAll(IEnumerable<object> items)
        {
            CheckReentrancy();
            var replacement = items.ToList();
            Items.Clear();
            foreach (var item in replacement) Items.Add(item);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}

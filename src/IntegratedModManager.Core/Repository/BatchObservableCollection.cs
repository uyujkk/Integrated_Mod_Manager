using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace IntegratedModManager.Core.Repository;

/// <summary>UI-thread-owned collection. Replace a snapshot with at most one Reset,
/// preserving normal ObservableCollection behavior for individual edits.</summary>
public sealed class BatchObservableCollection<T> : ObservableCollection<T>
{
    public bool ReplaceAll(IEnumerable<T> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        // Materialize before mutation: self-enumeration and failed enumeration
        // must not erase the previous display. Equality preserves item identity.
        T[] snapshot = values.ToArray();
        if (this.SequenceEqual(snapshot)) return false;
        CheckReentrancy();
        int previousCount = Count;
        Items.Clear();
        foreach (T value in snapshot) Items.Add(value);
        if (previousCount != Count) OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        return true;
    }

    private const int FewChanges = 8;

    /// <summary>
    /// Like <see cref="ReplaceAll"/>, but a few entries that came or went are put in or taken out one by one, so that a
    /// list keeps its other rows and its place. Many changes, or another order, still make one Reset.
    /// </summary>
    public bool Update(IEnumerable<T> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        T[] snapshot = values.ToArray();
        if (this.SequenceEqual(snapshot)) return false;
        var wanted = new HashSet<T>(snapshot);
        var present = new HashSet<T>(Items);
        T[] kept = [.. Items.Where(wanted.Contains)];
        int changes = Count - kept.Length + (snapshot.Length - kept.Length);
        if (kept.Length == 0 || changes > FewChanges || wanted.Count != snapshot.Length || present.Count != Count
            || !kept.SequenceEqual(snapshot.Where(present.Contains))) return ReplaceAll(snapshot);
        for (int index = Count - 1; index >= 0; index--)
            if (!wanted.Contains(this[index])) RemoveAt(index);
        for (int index = 0; index < snapshot.Length; index++)
            if (index >= Count || !EqualityComparer<T>.Default.Equals(this[index], snapshot[index])) Insert(index, snapshot[index]);
        return true;
    }
}

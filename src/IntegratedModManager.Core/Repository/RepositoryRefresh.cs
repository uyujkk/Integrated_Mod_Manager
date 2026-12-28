namespace IntegratedModManager.Core.Repository;

/// <summary>
/// Reading a repository again finds mostly what is shown already. An entry that is still there stays the same object,
/// so that the lists keep its row, its picture and the selection instead of drawing everything anew.
/// </summary>
public static class RepositoryRefresh
{
    /// <summary>
    /// The entries of <paramref name="found"/> in their order, each as its counterpart in <paramref name="shown"/> with the
    /// same path when there is one; <paramref name="update"/> brings that one (first) up to date from what was found (second).
    /// </summary>
    public static List<T> Keep<T>(IEnumerable<T> shown, IEnumerable<T> found, Func<T, string> path, Action<T, T> update) where T : class
    {
        var known = new Dictionary<string, T>(StringComparer.Ordinal);
        // Compared exactly: a folder renamed only in its letters is shown with its new name.
        foreach (T entry in shown) known.TryAdd(path(entry), entry);
        var result = new List<T>();
        foreach (T entry in found)
        {
            if (known.Remove(path(entry), out T? kept) && !ReferenceEquals(kept, entry)) update(kept, entry);
            result.Add(kept ?? entry);
        }
        return result;
    }
}

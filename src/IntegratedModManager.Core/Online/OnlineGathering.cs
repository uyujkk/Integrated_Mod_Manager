namespace IntegratedModManager.Core.Online;

/// <summary>
/// A list gathered from the site's pages because the site cannot filter it: of each page only the entries that fit are kept, and
/// they are shown in pages of their own. The site's pages are read one after another, only as far as the page shown needs.
/// </summary>
public sealed class OnlineGathering<T>(int pageSize, Func<T, int> id)
{
    private readonly List<T> _found = [];
    private readonly HashSet<int> _ids = [];

    /// <summary>The site's page to read next.</summary>
    public int NextSource { get; private set; } = 1;

    /// <summary>How many entries were looked at, and how many the site has.</summary>
    public int Checked { get; private set; }

    public int Total { get; private set; }

    public int Found => _found.Count;

    /// <summary>All of the site's pages were read.</summary>
    public bool IsComplete { get; private set; }

    /// <summary>Takes one page of the site: the entries that fit, in the order to show them, and how many it had.</summary>
    public void Add(IEnumerable<T> fitting, int looked, int total, int sourcePages)
    {
        // An entry moves to the next page when a new one comes in meanwhile.
        _found.AddRange(fitting.Where(entry => _ids.Add(id(entry))));
        NextSource++;
        Total = Math.Max(total, 0);
        IsComplete = NextSource > sourcePages;
        Checked = IsComplete ? Total : Math.Min(Checked + looked, Total);
    }

    public IReadOnlyList<T> PageOf(int number) => [.. _found.Skip((number - 1) * pageSize).Take(pageSize)];

    /// <summary>There is an entry after this page.</summary>
    public bool HasNext(int number) => _found.Count > number * pageSize;

    /// <summary>Nothing more has to be read to show this page and to know whether another follows.</summary>
    public bool IsReady(int number) => IsComplete || HasNext(number);
}

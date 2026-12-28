namespace IntegratedModManager.Core.Configuration;

/// <summary>
/// One hint per page on where its buttons are. Only a first install gets them; each is over once the user closed it or went on
/// to another page. Closing the app keeps the one on screen.
/// </summary>
public sealed class PageHints
{
    private static readonly string[] All = ["repository", "online", "updates", "shortcuts"];
    private readonly List<string> _pending;

    private PageHints(IEnumerable<string> pending) => _pending = [.. pending];

    /// <summary>All on a first install, else as saved: none in configs from before 5.1.0.</summary>
    public static PageHints Load(bool firstInstall, IReadOnlyCollection<string>? saved)
        => new(firstInstall ? All : All.Where(page => saved?.Contains(page, StringComparer.OrdinalIgnoreCase) == true));

    public IReadOnlyList<string> Pending => _pending;

    /// <summary>The page's hint was read; false when it was over before.</summary>
    public bool Finish(string page) => _pending.Remove(page);
}

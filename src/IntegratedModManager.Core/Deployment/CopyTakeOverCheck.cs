namespace IntegratedModManager.Core.Deployment;

/// <summary>
/// What a take-over of external folders may record (PR #200 re-checks): only plain folders that are there, readable,
/// and as the preview the user confirmed showed them. A folder gone, replaced by a link, unreadable or changed since is
/// not what the user recognised, and its record would pass to whatever is put at that path later.
/// </summary>
public static class CopyTakeOverCheck
{
    /// <summary>
    /// The folders of <paramref name="deployedPaths"/> a take-over must refuse. <paramref name="previewed"/> holds each
    /// folder's <see cref="ModInstallTransactions.StateOf"/> when the preview was made; a folder it does not name is
    /// refused too. Without <paramref name="previewed"/> only the kind of folder is checked.
    /// </summary>
    public static IReadOnlyList<string> Refused(IEnumerable<string> deployedPaths, IReadOnlyDictionary<string, string>? previewed)
    {
        ArgumentNullException.ThrowIfNull(deployedPaths);
        var refused = new List<string>();
        foreach (string path in deployedPaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string state = ModInstallTransactions.StateOf(path);
            // StateOf gives "folder:<digest>" only for a folder it read whole; a link, a file, nothing or an unreadable
            // folder gives something else.
            bool plainFolder = state.StartsWith("folder:", StringComparison.Ordinal) && !IsReparsePoint(path);
            bool asPreviewed = previewed is null || (previewed.TryGetValue(path, out string? seen) && seen == state);
            if (!plainFolder || !asPreviewed) refused.Add(path);
        }
        return refused;
    }

    private static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return true;
        }
    }
}

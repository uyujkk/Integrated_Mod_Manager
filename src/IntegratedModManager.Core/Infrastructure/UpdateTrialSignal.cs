namespace IntegratedModManager.Core.Infrastructure;

/// <summary>
/// The app's half of an update's trial start (PR #204 re-review). The updater starts the launcher with a one-time
/// token, the launcher passes it on in <see cref="EnvironmentVariable"/>, and the app, once its window is up, reports
/// it with its own process id in <see cref="ReadyFileName"/> in the install folder. Only that report confirms the new
/// version: an old process of the same path never has the token. LocalUpdateAgent reads the same file and lines.
/// </summary>
public static class UpdateTrialSignal
{
    public const string EnvironmentVariable = "IMM_UPDATE_TRIAL";
    public const string ReadyFileName = ".update-ready";

    /// <summary>The install folder: the parent of the app's own folder (WinUI3).</summary>
    public static string InstallRootOf(string appDirectory) =>
        Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDirectory)))
        ?? throw new ArgumentException("The app folder has no parent: " + appDirectory, nameof(appDirectory));

    /// <summary>
    /// Reports the trial named by <paramref name="token"/> as started by <paramref name="processId"/>; nothing when
    /// <paramref name="token"/> is empty (an ordinary start). Written whole: a new file, then moved into place.
    /// </summary>
    public static void ReportReady(string installRoot, string? token, int processId)
    {
        if (string.IsNullOrWhiteSpace(token)) return;
        string report = Path.Combine(installRoot, ReadyFileName);
        string temporary = report + ".tmp";
        File.WriteAllLines(temporary, ["token=" + token.Trim(), "pid=" + processId.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        File.Move(temporary, report, overwrite: true);
    }
}

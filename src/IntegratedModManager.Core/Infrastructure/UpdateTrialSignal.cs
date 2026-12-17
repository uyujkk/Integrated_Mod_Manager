namespace IntegratedModManager.Core.Infrastructure;

/// <summary>
/// The app's half of an update's trial start (PR #204 re-review). The updater starts the launcher with a one-time
/// token, the launcher passes it on in <see cref="EnvironmentVariable"/>, and the app, once its window is up, reports
/// it with its own process id in the install folder, in a file named <see cref="ReadyFilePrefix"/> and the token, so each
/// trial has its own (PR #204 fourth review). Only that report confirms the new version: an old process of the same path
/// never has the token. LocalUpdateAgent reads the same file and lines.
/// </summary>
public static class UpdateTrialSignal
{
    public const string EnvironmentVariable = "IMM_UPDATE_TRIAL";
    public const string ReadyFilePrefix = ".update-ready-";

    /// <summary>
    /// The report's file name for <paramref name="token"/>. The updater makes the token from 32 hex digits; anything
    /// else in the variable names no trial of it and could lead out of the folder, so it is refused.
    /// </summary>
    public static string ReadyFileNameFor(string token)
    {
        string trimmed = token.Trim();
        if (trimmed.Length is 0 or > 64 || !trimmed.All(Uri.IsHexDigit))
            throw new ArgumentException("Not an update's trial token: " + token, nameof(token));
        return ReadyFilePrefix + trimmed;
    }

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
        string report = Path.Combine(installRoot, ReadyFileNameFor(token));
        string temporary = report + ".tmp";
        File.WriteAllLines(temporary, ["token=" + token.Trim(), "pid=" + processId.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        File.Move(temporary, report, overwrite: true);
    }
}

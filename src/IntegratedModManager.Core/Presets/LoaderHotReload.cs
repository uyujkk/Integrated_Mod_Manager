namespace IntegratedModManager.Core.Presets;

/// <param name="Overwritten">
/// The file no longer held the expected bytes when it was protected, so no key was sent: the loader saved over it after
/// it was written (review finding 17).
/// </param>
public sealed record LoaderHotReloadResult(bool ReloadSent, bool FileKept, string? SendError, bool Overwritten = false);

// Makes a running 3DMigoto/XXMI loader pick up a d3dx_user.ini written while the game runs.
// On a config reload (F10 by default) the loader first saves its in-memory persist values to
// d3dx_user.ini and then reads the file. Keeping the file read-only across the key press makes
// that save fail, so the reload reads the values just written. Afterwards the original attributes
// come back. FileKept reports whether the file still has the written bytes; if the reload key
// did not arrive, the running loader will overwrite the file when the game exits.
// With expected bytes (what the caller wrote), the file is compared with them, not with whatever it holds when the
// reload starts: the loader may have saved over it in between (review finding 17).
public static class LoaderHotReload
{
    public static readonly TimeSpan DefaultHold = TimeSpan.FromSeconds(3);

    // One reload of a file at a time, from setting it read-only to putting its attributes back: a second reload that
    // started meanwhile (a snapshot and an overlay switch) took the first one's read-only flag for the file's own and
    // left the file read-only for good (external review P2-17).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> FileLocks = new(StringComparer.OrdinalIgnoreCase);

    public static async Task<LoaderHotReloadResult> ReloadAsync(
        string userIniPath, Func<CancellationToken, Task> sendReloadKey, TimeSpan hold, CancellationToken cancellationToken = default,
        byte[]? expected = null)
    {
        if (!string.Equals(Path.GetFileName(userIniPath), "d3dx_user.ini", StringComparison.OrdinalIgnoreCase) || !File.Exists(userIniPath))
        {
            throw new InvalidDataException("Choose the loader's d3dx_user.ini.");
        }

        SemaphoreSlim fileLock = FileLocks.GetOrAdd(Path.GetFullPath(userIniPath), _ => new SemaphoreSlim(1, 1));
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            return await ReloadLockedAsync(userIniPath, sendReloadKey, hold, cancellationToken, expected);
        }
        finally
        {
            fileLock.Release();
        }
    }

    private static async Task<LoaderHotReloadResult> ReloadLockedAsync(
        string userIniPath, Func<CancellationToken, Task> sendReloadKey, TimeSpan hold, CancellationToken cancellationToken, byte[]? expected)
    {
        FileAttributes original = File.GetAttributes(userIniPath);
        File.SetAttributes(userIniPath, original | FileAttributes.ReadOnly);
        string? sendError = null;
        bool kept;
        try
        {
            // Read once protected: nothing can save over it between this read and the key.
            byte[] written = await File.ReadAllBytesAsync(userIniPath, cancellationToken);
            if (expected is not null && !written.SequenceEqual(expected))
            {
                return new LoaderHotReloadResult(false, false, null, Overwritten: true);
            }

            try
            {
                await sendReloadKey(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                sendError = exception.Message;
            }

            if (sendError is null)
            {
                await Task.Delay(hold, cancellationToken);
            }

            // Compared while still protected, with what was there before the key.
            kept = (await File.ReadAllBytesAsync(userIniPath, CancellationToken.None)).SequenceEqual(written);
        }
        finally
        {
            File.SetAttributes(userIniPath, original);
        }

        return new LoaderHotReloadResult(sendError is null, kept, sendError);
    }
}

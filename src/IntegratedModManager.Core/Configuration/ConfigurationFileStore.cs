using System.Text;
using System.Text.Json;

namespace IntegratedModManager.Core.Configuration;

/// <param name="Text">The configuration text that passed validation.</param>
/// <param name="RestoredFromBackup">True when the file was invalid and the latest valid backup replaced it.</param>
/// <param name="DamagedCopy">When a backup replaced the file, the copy of what the file held before.</param>
public readonly record struct ConfigurationReadResult(string Text, bool RestoredFromBackup, string? DamagedCopy = null);

/// <summary>
/// Reads and writes the application's configuration files durably. Writes go through a
/// temporary file and an atomic replace, and keep timestamped backups (at most one per
/// backup interval, pruned to a fixed count). A read that fails or does not validate
/// restores the newest backup that does.
/// </summary>
public sealed class ConfigurationFileStore
{
    private readonly string _backupDirectory;
    private readonly int _keepBackups;
    private readonly TimeSpan _backupInterval;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action<TimeSpan> _wait;
    private readonly object _sync = new();
    private readonly Dictionary<string, DateTimeOffset> _lastBackupUtc = new(StringComparer.OrdinalIgnoreCase);

    // Another process that has the file open for a moment (a virus scanner, the search indexer, a sync client, or a UI
    // test reading the settings) makes the replace fail with "access denied" or a sharing violation. The replace is
    // tried again after each of these waits, about 0.4 s in all, before the write fails.
    private static readonly TimeSpan[] ReplaceRetryDelays =
    [
        TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200)
    ];

    /// <param name="wait">Waits between attempts to replace a file that is open elsewhere; tests pass their own.</param>
    public ConfigurationFileStore(
        string backupDirectory,
        int keepBackups = 10,
        TimeSpan? backupInterval = null,
        Func<DateTimeOffset>? clock = null,
        Action<TimeSpan>? wait = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupDirectory);
        _backupDirectory = backupDirectory;
        _keepBackups = Math.Max(1, keepBackups);
        _backupInterval = backupInterval ?? TimeSpan.FromMinutes(10);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _wait = wait ?? Thread.Sleep;
    }

    /// <summary>
    /// Returns the file's text when <paramref name="validator"/> accepts it. Otherwise the
    /// newest backup that validates is written back and returned; if none does, the
    /// original read or validation failure is rethrown.
    /// </summary>
    public ConfigurationReadResult Read(string filePath, Func<string, bool> validator)
    {
        ArgumentNullException.ThrowIfNull(validator);
        lock (_sync)
        {
            try
            {
                string text = File.ReadAllText(filePath, Encoding.UTF8);
                if (!validator(text))
                {
                    throw new InvalidDataException($"Invalid configuration file: {Path.GetFileName(filePath)}");
                }

                return new ConfigurationReadResult(text, false);
            }
            catch when (TryRestoreLatestBackup(filePath, validator, out string restoredText, out string? damagedCopy))
            {
                return new ConfigurationReadResult(restoredText, true, damagedCopy);
            }
        }
    }

    public void Write(string filePath, string content)
    {
        lock (_sync)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? AppContext.BaseDirectory;
            Directory.CreateDirectory(directory);

            DateTimeOffset now = _clock();
            if (File.Exists(filePath)
                && (!_lastBackupUtc.TryGetValue(filePath, out DateTimeOffset lastBackup) || now - lastBackup >= _backupInterval))
            {
                Directory.CreateDirectory(_backupDirectory);
                string backupName = $"{Path.GetFileName(filePath)}.{now:yyyyMMdd-HHmmssfff}.bak";
                File.Copy(filePath, Path.Combine(_backupDirectory, backupName), overwrite: false);
                _lastBackupUtc[filePath] = now;
                PruneBackups(filePath);
            }

            string temporaryPath = filePath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temporaryPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                ReplaceFile(temporaryPath, filePath);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }
    }

    /// <summary>
    /// Copies a file that did not read or validate to "name.unreadable-time" beside it, before a backup or the app's
    /// defaults are written over it, so what it held can still be repaired by hand (core review of c11cd84, finding
    /// 13). Returns the copy, or null when there is no such file. An identical earlier copy is reused.
    /// </summary>
    public string? PreserveUnreadable(string filePath)
    {
        lock (_sync)
        {
            if (!File.Exists(filePath)) return null;
            byte[] content = File.ReadAllBytes(filePath);
            string directory = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? AppContext.BaseDirectory;
            string name = Path.GetFileName(filePath);
            // An earlier copy that cannot be read (locked, no access) is only not reused: it must not stop this copy
            // from being made, and with it a backup from being restored (PR #194 re-check).
            foreach (string earlier in Directory.EnumerateFiles(directory, name + ".unreadable-*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (new FileInfo(earlier).Length == content.Length && File.ReadAllBytes(earlier).AsSpan().SequenceEqual(content))
                        return earlier;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            string copy = Path.Combine(directory, $"{name}.unreadable-{_clock():yyyyMMdd-HHmmssfff}");
            File.WriteAllBytes(copy, content);
            return copy;
        }
    }

    /// <summary>Validator for JSON configuration: the text must parse to a JSON object.</summary>
    public static bool IsJsonObject(string text)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private bool TryRestoreLatestBackup(string filePath, Func<string, bool> validator, out string restoredText, out string? damagedCopy)
    {
        restoredText = string.Empty;
        damagedCopy = null;
        string? candidate = null;
        try
        {
            if (!Directory.Exists(_backupDirectory))
            {
                return false;
            }

            // A backup that cannot be read (locked, or removed meanwhile) is skipped for the next older one, instead of
            // ending the search (core review re-check of PR #194).
            foreach (string backupPath in BackupsNewestFirst(filePath))
            {
                try
                {
                    string text = File.ReadAllText(backupPath, Encoding.UTF8);
                    if (validator(text))
                    {
                        candidate = text;
                        break;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            if (candidate is null)
            {
                return false;
            }

            // What the damaged file held may still be worth repairing by hand: it is copied aside before the backup
            // replaces it, and when that copy cannot be made the file is left as it is.
            damagedCopy = PreserveUnreadable(filePath);
            string restoreTemporaryPath = filePath + ".restore-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(restoreTemporaryPath, candidate, new UTF8Encoding(false));
                ReplaceFile(restoreTemporaryPath, filePath);
            }
            finally
            {
                if (File.Exists(restoreTemporaryPath)) File.Delete(restoreTemporaryPath);
            }

            restoredText = candidate;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Recovery is best effort: the caller then sees the original failure.
        }

        return false;
    }

    private void ReplaceFile(string source, string destination)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(source, destination, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < ReplaceRetryDelays.Length && IsHeldOpenElsewhere(ex))
            {
                _wait(ReplaceRetryDelays[attempt]);
            }
        }
    }

    // Access denied, or a sharing or lock violation (Win32 errors 32 and 33). A missing file or folder is not retried.
    private static bool IsHeldOpenElsewhere(Exception ex)
        => ex is UnauthorizedAccessException
            || (ex is IOException && (ex.HResult & 0xFFFF) is 32 or 33);

    private void PruneBackups(string filePath)
    {
        try
        {
            foreach (string staleBackup in BackupsNewestFirst(filePath).Skip(_keepBackups))
            {
                File.Delete(staleBackup);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A locked old backup is retried on the next write.
        }
    }

    /// <summary>
    /// Whether any backup of <paramref name="filePath"/> is kept (external review P2-31): a missing file with backups was
    /// lost, not never written, and <see cref="Read"/> then restores the newest valid backup.
    /// </summary>
    public bool HasBackup(string filePath)
    {
        lock (_sync)
        {
            try
            {
                return Directory.Exists(_backupDirectory) && BackupsNewestFirst(filePath).Any();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    private IEnumerable<string> BackupsNewestFirst(string filePath) =>
        Directory.EnumerateFiles(_backupDirectory, Path.GetFileName(filePath) + ".*.bak", SearchOption.TopDirectoryOnly)
            .OrderByDescending(File.GetLastWriteTimeUtc);
}

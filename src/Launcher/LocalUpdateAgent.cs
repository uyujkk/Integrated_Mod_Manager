using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("Integrated Mod Manager Local Update Agent")]
[assembly: AssemblyDescription("Installs a downloaded Integrated Mod Manager release after the user confirms the update.")]
[assembly: AssemblyCompany("uyujkk")]
[assembly: AssemblyProduct("Integrated Mod Manager")]
[assembly: AssemblyCopyright("Copyright (c) 2026 uyujkk")]
[assembly: AssemblyVersion("4.9.1.0")]
[assembly: AssemblyFileVersion("4.9.1.0")]
[assembly: AssemblyInformationalVersion("4.9.1")]
#if UPDATE_AGENT_TESTS
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("IntegratedModManager.UpdateAgent.Tests")]
#endif

internal static class LocalUpdateAgent
{
    private const uint MessageBoxIconError = 0x10;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

    private const string ManagedFilesManifestName = ".managed-files.txt";

    /// <summary>
    /// In the install folder while an update is changing it (pre-release review): its first line names the update's
    /// backup folder, which holds the journal of what to put back and a copy of this agent. The launcher finds it on
    /// the next start after the update was cut off (power loss, a killed process) and runs that agent with
    /// <c>--recover-install-root</c> before the app starts, so a mix of old and new files is never started.
    /// </summary>
    internal const string PendingUpdateMarkerName = ".update-in-progress";
    internal const string UpdateJournalName = "update-journal.txt";
    internal const string RecoveryAgentName = "LocalUpdateAgent.exe";

    /// <summary>
    /// Second line of the marker while every new file is in place and the updater waits to see the new version start.
    /// A launcher that finds it while the update still holds its lock starts the app (the updater started it); found
    /// with the lock free, the update was cut off before the start was confirmed, and the install is put back.
    /// </summary>
    internal const string StartingPhaseLine = "phase=starting";

    /// <summary>
    /// Start of the report the app the trial start launched writes into the install folder (IntegratedModManager.Core's
    /// UpdateTrialSignal), once its window is up: this prefix and the trial's token name the file, which holds "token="
    /// and "pid=" lines. Only this update's report, from a process that runs this install's program, confirms the new
    /// version (PR #204 re-review). One file per trial, so an updater that did not start this trial never reads or
    /// removes its report (PR #204 fourth review).
    /// </summary>
    internal const string TrialReadyFilePrefix = ".update-ready-";

    internal static string TrialReportPath(string installRoot, string trialToken) =>
        Path.Combine(installRoot, TrialReadyFilePrefix + trialToken);

    /// <summary>A file being written in place of the one beside it; it never stays past a finished update.</summary>
    internal const string ReplacementSuffix = ".imm-update-new";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool MoveFileExW(string existingFileName, string newFileName, uint flags);

    private const uint MoveFileReplaceExisting = 0x1;
    private const uint MoveFileWriteThrough = 0x8;

    /// <summary>
    /// The lock an update and a recovery of one install folder both hold while they change it (pre-release review), so
    /// a launcher started during an update never puts files back under it. WinUILauncher.cs builds the same name with
    /// the same code; a test checks the two stay alike.
    /// </summary>
    internal static string UpdateLockName(string installRoot)
    {
        string key = Path.GetFullPath(installRoot).TrimEnd('\\', '/').ToUpperInvariant();
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
            return "Local\\IntegratedModManager.Update." + BitConverter.ToString(hash).Replace("-", string.Empty);
        }
    }

    /// <summary>
    /// Takes the install folder's update lock, waiting at most <paramref name="wait"/>; null when another update or
    /// recovery still holds it. A lock left by a process that ended without letting go is taken over: that process
    /// changes nothing any more. Dispose of the result (it lets go) on the thread that took it.
    /// </summary>
    internal static UpdateLock TryAcquireUpdateLock(string installRoot, TimeSpan wait)
    {
        var mutex = new Mutex(false, UpdateLockName(installRoot));
        try
        {
            if (mutex.WaitOne(wait)) return new UpdateLock(mutex);
        }
        catch (AbandonedMutexException)
        {
            return new UpdateLock(mutex);
        }
        mutex.Dispose();
        return null;
    }

    internal sealed class UpdateLock : IDisposable
    {
        private Mutex _mutex;
        internal UpdateLock(Mutex mutex) => _mutex = mutex;

        public void Dispose()
        {
            if (_mutex == null) return;
            _mutex.ReleaseMutex();
            _mutex.Dispose();
            _mutex = null;
        }
    }

    /// <summary>
    /// Throws when an earlier update of this install was cut off and not yet put back: a new one would replace the
    /// marker, and with it the only record of what to put back. Starting the app through its launcher recovers first.
    /// </summary>
    internal static void EnsureNoUnfinishedUpdate(string installRoot)
    {
        if (File.Exists(LongPath(Path.Combine(installRoot, PendingUpdateMarkerName))))
            throw new InvalidOperationException(
                "An earlier update of this install was cut off and has not been put back yet. Start Integrated Mod Manager with IntegratedModManager.exe once to put it back, then update again.");
    }

    /// <summary>
    /// <see cref="RecoverInterruptedUpdate"/> under the update lock, waiting for it at most <paramref name="wait"/>.
    /// While an update or another recovery still holds it, nothing is changed and that is the one reason returned.
    /// </summary>
    internal static List<string> RecoverUnderLock(string installRoot, TimeSpan wait, out string backupFolder)
    {
        backupFolder = string.Empty;
        using (UpdateLock held = TryAcquireUpdateLock(installRoot, wait))
        {
            if (held == null)
                return new List<string> { "An update or recovery of this install is still running; nothing was changed. Start the app again once it has finished." };
            return RecoverInterruptedUpdate(installRoot, out backupFolder);
        }
    }
    private static readonly string[] PreservedRelativePaths =
    {
        "config.ini",
        "beta-shell.json",
        Path.Combine("WinUI3", "config.ini"),
        Path.Combine("WinUI3", "beta-shell.json"),
        "copy-review-pending.json",
        Path.Combine("WinUI3", "copy-review-pending.json"),
        Path.Combine("WinUI3", "cache", "app-index.db"),
        Path.Combine("WinUI3", "cache", "app-index.db-wal"),
        Path.Combine("WinUI3", "cache", "app-index.db-shm")
    };
    private static readonly string[] PreservedDirectoryPrefixes =
    {
        "backups" + Path.DirectorySeparatorChar,
        Path.Combine("WinUI3", "backups") + Path.DirectorySeparatorChar,
        Path.Combine("WinUI3", "cache") + Path.DirectorySeparatorChar,
        Path.Combine("WinUI3", "diagnostics") + Path.DirectorySeparatorChar,
        Path.Combine("WinUI3", "snapshots") + Path.DirectorySeparatorChar
    };

#if !UPDATE_AGENT_TESTS
    [STAThread]
    // A plain Windows error box, so the updater needs no Windows Forms and runs on the base .NET runtime.
    private static void ShowError(string text, string caption) => MessageBoxW(IntPtr.Zero, text, caption, MessageBoxIconError);

    private static int Main(string[] args)
    {
        Dictionary<string, string> options = ParseArguments(args);
        if (options.TryGetValue("recover-install-root", out string recoverRoot))
        {
            // Started by the launcher after an update was cut off: put the install back as it was before it.
            options.TryGetValue("language", out string recoverLanguage);
            bool recoverEnglish = string.Equals(recoverLanguage, "en", StringComparison.OrdinalIgnoreCase);
            List<string> left;
            string backupFolder = string.Empty;
            try
            {
                left = RecoverUnderLock(Path.GetFullPath(recoverRoot), TimeSpan.FromSeconds(30), out backupFolder);
            }
            catch (Exception ex)
            {
                left = new List<string> { ex.Message };
            }
            if (left.Count == 0) return 0;
            ShowError(RollbackMessage(recoverEnglish, false, backupFolder, left, recoverEnglish
                    ? "The last update was cut off before it finished."
                    : "上次更新在完成前被中断。"),
                recoverEnglish ? "Update Failed" : "更新失败");
            return 1;
        }

        string packagePath;
        string installRoot;
        string launcherPath;
        string processIdText;
        string language;
        string expectedVersion;

        if (!options.TryGetValue("package", out packagePath) ||
            !options.TryGetValue("install-root", out installRoot) ||
            !options.TryGetValue("launcher", out launcherPath) ||
            !options.TryGetValue("process-id", out processIdText))
        {
            return 2;
        }

        options.TryGetValue("language", out language);
        options.TryGetValue("expected-version", out expectedVersion);
        bool english = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        string extractionRoot = Path.Combine(Path.GetTempPath(), "IntegratedModManagerUpdate-" + Guid.NewGuid().ToString("N"));
        string updateBackupRoot = string.Empty;
        string backupFilesRoot = string.Empty;
        var createdFiles = new List<string>();
        // Every file copied into the backup before the update writes anything: the rollback must find each one
        // again, and a backup that went missing counts as not restored (PR #191 re-check).
        var backedUpFiles = new List<string>();
        // Set once this run wrote its own marker: only then may it remove one. A marker from another update or one cut
        // off earlier stays for its own recovery.
        bool journalBegun = false;
        UpdateLock updateLock = null;
        // Another update or recovery holds the lock: this one changed nothing, and the install is that one's to finish.
        bool lockRefused = false;
        // Set only once this update starts its own trial: its report is the one file it may remove.
        string trialToken = null;

        try
        {
            packagePath = Path.GetFullPath(packagePath);
            installRoot = Path.GetFullPath(installRoot);
            launcherPath = Path.GetFullPath(launcherPath);
            string updateBackupsRoot = Path.Combine(installRoot, "backups", "updates");
            updateBackupRoot = Path.Combine(
                updateBackupsRoot,
                DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-v" + NormalizeVersionLabel(expectedVersion));
            backupFilesRoot = Path.Combine(updateBackupRoot, "files");

            if (!File.Exists(LongPath(packagePath)))
            {
                throw new FileNotFoundException("The update package was not found.", packagePath);
            }

            WaitForApplicationExit(processIdText);
            // Held until this update has finished or been put back, so a launcher started meanwhile neither starts the
            // app on half the files nor puts files back under this update (pre-release review).
            updateLock = TryAcquireUpdateLock(installRoot, TimeSpan.FromSeconds(30));
            if (updateLock == null)
            {
                lockRefused = true;
                throw new InvalidOperationException("Another update or recovery of this install is still running.");
            }
            EnsureNoUnfinishedUpdate(installRoot);
            Directory.CreateDirectory(LongPath(extractionRoot));

            string payloadExtractionRoot = Path.Combine(extractionRoot, "payload");
            Directory.CreateDirectory(LongPath(payloadExtractionRoot));
            ExtractZipSafely(packagePath, payloadExtractionRoot);

            string payloadRoot = FindPayloadRoot(payloadExtractionRoot);
            ValidatePayload(payloadRoot, expectedVersion);
            HashSet<string> newManagedFiles = BuildPayloadManagedFileSet(payloadRoot);
            HashSet<string> previousManagedFiles = ReadManagedFileSet(installRoot);
            List<string> obsoleteManagedFiles = previousManagedFiles
                .Except(newManagedFiles, StringComparer.OrdinalIgnoreCase)
                .Where(path => !IsPreserved(path))
                .ToList();
            Directory.CreateDirectory(LongPath(backupFilesRoot));
            // The app was started again while this update prepared (before it held the lock, or not through the
            // launcher): its files are in use, so nothing is changed (PR #204 re-review).
            if (IsApplicationRunningFrom(installRoot))
            {
                throw new InvalidOperationException("Integrated Mod Manager was started again before the update could change its files. Close it and update again.");
            }
            BackupFilesThatWillBeReplaced(payloadRoot, installRoot, backupFilesRoot, obsoleteManagedFiles, backedUpFiles);
            // On disk before the install folder changes (pre-release review): what to put back and how, so an update
            // cut off from here on is undone on the next start instead of leaving old and new files mixed.
            BeginUpdateJournal(installRoot, updateBackupRoot, backupFilesRoot, backedUpFiles,
                FilesTheUpdateWillCreate(payloadRoot, installRoot), Environment.ProcessPath);
            journalBegun = true;
            CopyPayload(payloadRoot, installRoot, createdFiles);
            DeleteObsoleteManagedFiles(installRoot, obsoleteManagedFiles);
            WriteManagedFileSet(installRoot, newManagedFiles, createdFiles);
            RestorePreservedConfiguration(backupFilesRoot, installRoot);
            WriteUpdateBackupManifest(updateBackupRoot, installRoot, expectedVersion, createdFiles);
            // Every file of the new version is in place, but the marker stays until the new version is seen running
            // (PR #204 re-review): an update cut off while it waits, or while it puts the old files back after a failed
            // start, is still put back on the next start. Meanwhile the launcher it starts may start the app.
            // The token lets only the launcher started here start the app while this update holds the lock, and only
            // the app it starts confirm the update (PR #204 re-review).
            trialToken = Guid.NewGuid().ToString("N");
            MarkUpdateStarting(installRoot, updateBackupRoot, trialToken);

            Process launcherProcess = Process.Start(new ProcessStartInfo
            {
                FileName = launcherPath,
                Arguments = "--update-trial " + trialToken,
                WorkingDirectory = installRoot,
                UseShellExecute = true
            });
            string expectedRuntime = Path.GetFullPath(Path.Combine(installRoot, "WinUI3", "ModFolderCopier.WinUI.exe"));
            if (launcherProcess == null
                || !WaitForTrialReady(installRoot, trialToken, expectedRuntime, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(3)))
            {
                throw new InvalidOperationException("The updated application did not report that it started within 30 seconds.");
            }

            // The new version is running: from here nothing may roll it back, and nothing is left to recover.
            EndUpdateJournal(installRoot);
            RecordUpdateSuccess(installRoot, packagePath, updateBackupsRoot, updateBackupRoot);
            return 0;
        }
        catch (Exception ex)
        {
            // Only an empty list means the install is back as it was; anything left is named, never reported as restored
            // (core review of c11cd84, finding 05). Before this update wrote its journal it changed nothing in the
            // install, so there is nothing to put back, and no file of another update is touched (PR #204 re-review).
            List<string> unrestored = new List<string>();
            if (journalBegun)
            {
                try
                {
                    // Launchers started from here on put the install back instead of starting the app.
                    MarkUpdateRollingBack(installRoot, updateBackupRoot);
                }
                catch
                {
                    // A marker still saying "starting" is only read while this update holds the lock.
                }
                try
                {
                    unrestored = RollBackFiles(backupFilesRoot, installRoot, createdFiles, backedUpFiles);
                }
                catch (Exception rollbackError)
                {
                    unrestored = new List<string> { rollbackError.Message };
                }
            }

            bool restored = unrestored.Count == 0;
            // Put back whole: nothing for the next start to recover. Otherwise the marker stays, and the next start
            // tries again before the app runs.
            if (restored && journalBegun)
            {
                try { EndUpdateJournal(installRoot); }
                catch
                {
                    // A marker left behind only makes the next start put back the same files again.
                }
            }
            try
            {
                File.WriteAllText(
                    LongPath(Path.Combine(installRoot, "update-rollback.log")),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine + ex
                    + (restored ? string.Empty : Environment.NewLine + "Not restored:" + Environment.NewLine + string.Join(Environment.NewLine, unrestored)));
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "IntegratedModManagerUpdate-error.log"), ex.ToString());
            }
            catch
            {
                // Reporting the failure must not hide it.
            }

            // The launcher started next must not find the lock still held by this update.
            updateLock?.Dispose();
            updateLock = null;
            // A half-restored install may mix old and new files: it is not started again. Nor is it while another
            // update holds the lock: that one starts the app when it is done.
            if (restored && !lockRefused)
            {
                TryRestartExistingApplication(launcherPath, installRoot);
            }

            ShowError(RollbackMessage(english, restored, backupFilesRoot, unrestored, ex.Message), english ? "Update Failed" : "更新失败");
            return 1;
        }
        finally
        {
            if (trialToken != null)
            {
                DeleteTrialReport(installRoot, trialToken);
            }
            updateLock?.Dispose();
            try
            {
                if (Directory.Exists(LongPath(extractionRoot)))
                {
                    DeleteDirectoryTreeSafely(extractionRoot);
                }
            }
            catch
            {
                // A leftover extraction folder is removed by the next update's stale-folder cleanup.
            }
        }
    }
#endif

    // Issue #16: .NET Framework passes paths straight to Win32, which rejects >= 248/260 characters
    // unless Windows long paths are enabled system-wide. Paths stay normal inside the agent; only the
    // file-system calls get the \\?\ form, so no Windows setting is needed.
    private const int LongPathThreshold = 240;
    private const string ExtendedPrefix = @"\\?\";

    internal static string LongPath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length < LongPathThreshold || path.StartsWith(ExtendedPrefix, StringComparison.Ordinal))
        {
            return path;
        }

        string full = Path.GetFullPath(path);
        return full.StartsWith(@"\\", StringComparison.Ordinal)
            ? ExtendedPrefix + "UNC" + full.Substring(1)
            : ExtendedPrefix + full;
    }

    internal static string NormalPath(string path)
    {
        if (path.StartsWith(ExtendedPrefix + "UNC" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return @"\" + path.Substring(ExtendedPrefix.Length + 3);
        }

        return path.StartsWith(ExtendedPrefix, StringComparison.Ordinal) ? path.Substring(ExtendedPrefix.Length) : path;
    }

    private static string[] GetFilesRecursive(string root)
    {
        return Directory.GetFiles(LongPath(root), "*", SearchOption.AllDirectories).Select(NormalPath).ToArray();
    }

    private static void CreateDirectoryFor(string file)
    {
        Directory.CreateDirectory(LongPath(Path.GetDirectoryName(file)));
    }

    internal static string NormalizeVersionLabel(string version)
    {
        string normalized = string.IsNullOrWhiteSpace(version) ? "unknown" : version.Trim();
        foreach (char invalid in Path.GetInvalidFileNameChars())
        {
            normalized = normalized.Replace(invalid, '-');
        }

        return normalized;
    }

    private static void WriteUpdateBackupManifest(
        string updateBackupRoot,
        string installRoot,
        string expectedVersion,
        IEnumerable<string> createdFiles)
    {
        Directory.CreateDirectory(LongPath(updateBackupRoot));
        File.WriteAllLines(
            LongPath(Path.Combine(updateBackupRoot, "backup-manifest.txt")),
            new[]
            {
                "created_at=" + DateTimeOffset.Now.ToString("O"),
                "install_root=" + installRoot,
                "target_version=" + expectedVersion
            });
        File.WriteAllLines(
            LongPath(Path.Combine(updateBackupRoot, "created-files.txt")),
            createdFiles.Select(path => GetRelativePath(installRoot, path)));
    }

    private static void TryRestartExistingApplication(string launcherPath, string installRoot)
    {
        try
        {
            if (File.Exists(LongPath(launcherPath)))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = launcherPath,
                    WorkingDirectory = installRoot,
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            // If the old version cannot be restarted, the user starts it; the files are already restored.
        }
    }

    /// <summary>
    /// Notes the update in update-success.log and prunes old update backups, once the new version has started. Neither
    /// may fail the update: a log that could not be written rolled back a version that was already running (core review
    /// of 4.9.0, P2).
    /// </summary>
    internal static void RecordUpdateSuccess(string installRoot, string packagePath, string backupsRoot, string currentBackupRoot)
    {
        try
        {
            File.WriteAllText(
                LongPath(Path.Combine(installRoot, "update-success.log")),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine + Path.GetFileName(packagePath));
        }
        catch
        {
            // A note only: the update itself is done.
        }

        PruneUpdateBackups(backupsRoot, currentBackupRoot, 3);
    }

    private static void PruneUpdateBackups(string backupsRoot, string currentBackupRoot, int keepCount)
    {
        try
        {
            if (!Directory.Exists(LongPath(backupsRoot)))
            {
                return;
            }

            // Compare normal-form names: a prefixed listing must never look unlike the current backup.
            foreach (string staleDirectory in Directory.GetDirectories(LongPath(backupsRoot))
                         .Select(NormalPath)
                         .Where(path => !string.Equals(path, currentBackupRoot, StringComparison.OrdinalIgnoreCase))
                         .OrderByDescending(path => Directory.GetLastWriteTimeUtc(LongPath(path)))
                         .Skip(Math.Max(0, keepCount - 1)))
            {
                DeleteDirectoryTreeSafely(staleDirectory);
            }
        }
        catch
        {
            // Housekeeping only: a locked old folder is tried again next time.
        }
    }

    internal static Dictionary<string, string> ParseArguments(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index + 1 < args.Length; index += 2)
        {
            if (args[index].StartsWith("--", StringComparison.Ordinal))
            {
                options[args[index].Substring(2)] = args[index + 1];
            }
        }

        return options;
    }

    private static void WaitForApplicationExit(string processIdText)
    {
        int processId;
        if (!int.TryParse(processIdText, out processId))
        {
            return;
        }

        try
        {
            using (Process process = Process.GetProcessById(processId))
            {
                if (!process.WaitForExit(30000))
                {
                    throw new TimeoutException("The application did not exit within 30 seconds.");
                }
            }
        }
        catch (ArgumentException)
        {
            // The process had already exited.
        }
    }

    internal static void ExtractZipSafely(string packagePath, string destinationRoot)
    {
        string normalizedRoot = Path.GetFullPath(destinationRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using (FileStream stream = File.OpenRead(LongPath(packagePath)))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (IsZipLinkEntry(entry))
                {
                    throw new InvalidDataException("The update package contains a symbolic link or reparse point: " + entry.FullName);
                }

                string relativePath = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                string destinationPath = Path.GetFullPath(Path.Combine(destinationRoot, relativePath));
                if (!destinationPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("The update package contains an unsafe path: " + entry.FullName);
                }

                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(LongPath(destinationPath));
                    continue;
                }

                string destinationDirectory = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrEmpty(destinationDirectory))
                {
                    Directory.CreateDirectory(LongPath(destinationDirectory));
                }

                using (Stream input = entry.Open())
                using (FileStream output = new FileStream(LongPath(destinationPath), FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                }
            }
        }
    }

    internal static bool IsZipLinkEntry(ZipArchiveEntry entry)
    {
        int unixFileType = (entry.ExternalAttributes >> 16) & 0xF000;
        bool unixSymbolicLink = unixFileType == 0xA000;
        bool windowsReparsePoint = (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0;
        return unixSymbolicLink || windowsReparsePoint;
    }

    internal static string FindPayloadRoot(string extractionRoot)
    {
        if (IsPayloadRoot(extractionRoot))
        {
            return extractionRoot;
        }

        string[] candidates = Directory.GetDirectories(LongPath(extractionRoot), "*", SearchOption.AllDirectories)
            .Select(NormalPath)
            .Where(IsPayloadRoot)
            .OrderBy(path => path.Count(character => character == Path.DirectorySeparatorChar))
            .ToArray();

        if (candidates.Length == 0)
        {
            throw new InvalidDataException("The ZIP is not an Integrated Mod Manager release package.");
        }

        return candidates[0];
    }

    private static bool IsPayloadRoot(string path)
    {
        bool hasLauncher = File.Exists(LongPath(Path.Combine(path, "IntegratedModManager.exe"))) ||
                           File.Exists(LongPath(Path.Combine(path, "ModFolderCopier.exe")));
        return hasLauncher && File.Exists(LongPath(Path.Combine(path, "WinUI3", "ModFolderCopier.WinUI.exe")));
    }

    private static void ValidatePayload(string payloadRoot, string expectedVersionText)
    {
        string launcherPath = File.Exists(LongPath(Path.Combine(payloadRoot, "IntegratedModManager.exe")))
            ? Path.Combine(payloadRoot, "IntegratedModManager.exe")
            : Path.Combine(payloadRoot, "ModFolderCopier.exe");
        var launcherInfo = new FileInfo(LongPath(launcherPath));
        string runtimePath = Path.Combine(payloadRoot, "WinUI3", "ModFolderCopier.WinUI.exe");
        var runtimeInfo = new FileInfo(LongPath(runtimePath));
        if (launcherInfo.Length == 0 || runtimeInfo.Length == 0)
        {
            throw new InvalidDataException("The update package contains an empty executable.");
        }

        Version expectedVersion;
        Version payloadVersion;
        string payloadVersionText = FileVersionInfo.GetVersionInfo(runtimePath).FileVersion;
        if (!string.IsNullOrWhiteSpace(expectedVersionText) &&
            (!Version.TryParse(expectedVersionText, out expectedVersion) ||
             !Version.TryParse(payloadVersionText, out payloadVersion) ||
             expectedVersion.Major != payloadVersion.Major ||
             expectedVersion.Minor != payloadVersion.Minor ||
             expectedVersion.Build != payloadVersion.Build))
        {
            throw new InvalidDataException("The version in the ZIP filename does not match the application files inside it.");
        }
    }

    /// <summary>
    /// Copies every installed file the update will replace or delete into <paramref name="backupRoot"/> and adds its
    /// path, relative to both roots, to <paramref name="backedUpFiles"/> as soon as it is copied.
    /// </summary>
    internal static void BackupFilesThatWillBeReplaced(
        string payloadRoot,
        string installRoot,
        string backupRoot,
        IEnumerable<string> obsoleteManagedFiles,
        List<string> backedUpFiles)
    {
        foreach (string preservedPath in PreservedRelativePaths)
        {
            BackupFileIfPresent(installRoot, backupRoot, preservedPath, backedUpFiles);
        }
        BackupFileIfPresent(installRoot, backupRoot, ManagedFilesManifestName, backedUpFiles);

        foreach (string sourceFile in GetFilesRecursive(payloadRoot))
        {
            string relativePath = GetRelativePath(payloadRoot, sourceFile);
            if (IsPreserved(relativePath))
            {
                continue;
            }

            BackupFileIfPresent(installRoot, backupRoot, relativePath, backedUpFiles);
        }

        foreach (string obsoletePath in obsoleteManagedFiles)
        {
            BackupFileIfPresent(installRoot, backupRoot, obsoletePath, backedUpFiles);
        }
    }

    private static void BackupFileIfPresent(string installRoot, string backupRoot, string relativePath, List<string> backedUpFiles)
    {
        string installedFile = GetPathInsideRoot(installRoot, relativePath);
        if (!File.Exists(LongPath(installedFile)))
        {
            return;
        }

        string backupFile = GetPathInsideRoot(backupRoot, relativePath);
        CreateDirectoryFor(backupFile);
        File.Copy(LongPath(installedFile), LongPath(backupFile), true);
        if (!backedUpFiles.Contains(relativePath, StringComparer.OrdinalIgnoreCase))
        {
            backedUpFiles.Add(relativePath);
        }
    }

    /// <summary>
    /// The files <see cref="CopyPayload"/> and <see cref="WriteManagedFileSet"/> will add, relative to the install folder:
    /// those of the payload not there yet, and the file list when there is none. Known before anything is copied.
    /// </summary>
    internal static List<string> FilesTheUpdateWillCreate(string payloadRoot, string installRoot)
    {
        var created = new List<string>();
        foreach (string sourceFile in GetFilesRecursive(payloadRoot))
        {
            string relativePath = GetRelativePath(payloadRoot, sourceFile);
            if (IsPreserved(relativePath) || string.Equals(relativePath, ManagedFilesManifestName, StringComparison.OrdinalIgnoreCase)) continue;
            if (!File.Exists(LongPath(GetPathInsideRoot(installRoot, relativePath)))) created.Add(relativePath);
        }
        if (!File.Exists(LongPath(Path.Combine(installRoot, ManagedFilesManifestName)))) created.Add(ManagedFilesManifestName);
        return created;
    }

    /// <summary>
    /// Writes the update's journal into its backup folder, copies <paramref name="agentPath"/> (this agent) beside it,
    /// and only then the marker into the install folder, each flushed to disk. Until the marker is there nothing in the
    /// install folder has changed; once it is, <see cref="RecoverInterruptedUpdate"/> can undo whatever happened next.
    /// </summary>
    internal static void BeginUpdateJournal(string installRoot, string updateBackupRoot, string backupFilesRoot,
        IEnumerable<string> backedUpFiles, IEnumerable<string> filesToCreate, string agentPath)
    {
        Directory.CreateDirectory(LongPath(updateBackupRoot));
        var lines = new List<string> { "backup_files_root=" + backupFilesRoot };
        lines.AddRange(backedUpFiles.Select(path => "backed_up=" + path));
        lines.AddRange(filesToCreate.Select(path => "creates=" + path));
        WriteDurably(Path.Combine(updateBackupRoot, UpdateJournalName), lines);
        if (!string.IsNullOrWhiteSpace(agentPath) && File.Exists(LongPath(agentPath)))
        {
            string agentCopy = Path.Combine(updateBackupRoot, RecoveryAgentName);
            File.Copy(LongPath(agentPath), LongPath(agentCopy), true);
            using (var stream = new FileStream(LongPath(agentCopy), FileMode.Open, FileAccess.ReadWrite)) stream.Flush(true);
        }
        WriteDurably(Path.Combine(installRoot, PendingUpdateMarkerName), new[] { updateBackupRoot });
    }

    /// <summary>
    /// Every new file is in place; the marker says so, with the trial start's token, until the new version is seen
    /// running.
    /// </summary>
    internal static void MarkUpdateStarting(string installRoot, string updateBackupRoot, string trialToken)
    {
        WriteDurably(Path.Combine(installRoot, PendingUpdateMarkerName),
            new[] { updateBackupRoot, StartingPhaseLine, "token=" + trialToken });
    }

    /// <summary>
    /// True when a process of this install's program runs now, read by each process's own path. A process whose path
    /// cannot be read is not counted: it is not one of this user's started from here.
    /// </summary>
    internal static bool IsApplicationRunningFrom(string installRoot)
    {
        string root = Path.GetFullPath(installRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (Process process in Process.GetProcessesByName("ModFolderCopier.WinUI"))
        {
            using (process)
            {
                try
                {
                    string path = process.MainModule == null ? string.Empty : process.MainModule.FileName;
                    if (!process.HasExited && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
                {
                    // Exited meanwhile, or not readable by this user.
                }
            }
        }
        return false;
    }

    /// <summary>
    /// The process id the app reported for this trial, or false while no report with <paramref name="trialToken"/> is
    /// there (none yet, or one from another start).
    /// </summary>
    internal static bool TryReadTrialReport(string installRoot, string trialToken, out int processId)
    {
        processId = 0;
        string report = TrialReportPath(installRoot, trialToken);
        try
        {
            if (!File.Exists(LongPath(report))) return false;
            string[] lines = File.ReadAllLines(LongPath(report));
            if (!lines.Any(line => string.Equals(line.Trim(), "token=" + trialToken, StringComparison.Ordinal))) return false;
            string pid = lines.Select(line => line.Trim()).FirstOrDefault(line => line.StartsWith("pid=", StringComparison.Ordinal));
            return pid != null && int.TryParse(pid.Substring("pid=".Length), out processId) && processId > 0;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Waits at most <paramref name="timeout"/> for the app this trial started to report with its token, then checks
    /// that the reporting process runs <paramref name="expectedRuntime"/> and is still running after
    /// <paramref name="settle"/>. An old process of the same path never has the token, so it cannot confirm the update.
    /// </summary>
    internal static bool WaitForTrialReady(string installRoot, string trialToken, string expectedRuntime, TimeSpan timeout, TimeSpan settle)
    {
        DateTime deadline = DateTime.UtcNow.Add(timeout);
        while (DateTime.UtcNow < deadline)
        {
            if (TryReadTrialReport(installRoot, trialToken, out int processId))
            {
                try
                {
                    using (Process process = Process.GetProcessById(processId))
                    {
                        string path = process.MainModule == null ? string.Empty : process.MainModule.FileName;
                        if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(expectedRuntime), StringComparison.OrdinalIgnoreCase)) return false;
                        Thread.Sleep(settle);
                        return !process.HasExited;
                    }
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
                {
                    return false;
                }
            }
            Thread.Sleep(250);
        }
        return false;
    }

    // Only this trial's own report: another update's stays for that update to read.
    internal static void DeleteTrialReport(string installRoot, string trialToken)
    {
        try
        {
            string report = TrialReportPath(installRoot, trialToken);
            if (!string.IsNullOrEmpty(installRoot) && File.Exists(LongPath(report))) File.Delete(LongPath(report));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            // A stale report names another token and confirms nothing.
        }
    }

    /// <summary>The new version did not start: the marker goes back to meaning "put back" while the files are.</summary>
    internal static void MarkUpdateRollingBack(string installRoot, string updateBackupRoot)
    {
        WriteDurably(Path.Combine(installRoot, PendingUpdateMarkerName), new[] { updateBackupRoot });
    }

    /// <summary>The new version is running, or the old one was put back whole: nothing is left to recover.</summary>
    internal static void EndUpdateJournal(string installRoot)
    {
        string marker = Path.Combine(installRoot, PendingUpdateMarkerName);
        if (File.Exists(LongPath(marker))) File.Delete(LongPath(marker));
    }

    /// <summary>
    /// Undoes an update that was cut off: removes the files it was to create and puts every backed-up file back, as the
    /// journal its marker names says. Returns what could not be put back; only an empty list means the install is as it
    /// was before the update, and only then is the marker removed. Without a readable journal nothing is changed and
    /// that is reported. <paramref name="backupFolder"/> is the folder of backed-up files, for the message.
    /// </summary>
    internal static List<string> RecoverInterruptedUpdate(string installRoot, out string backupFolder)
    {
        backupFolder = string.Empty;
        string marker = Path.Combine(installRoot, PendingUpdateMarkerName);
        if (!File.Exists(LongPath(marker))) return new List<string>();
        string updateBackupRoot = File.ReadAllLines(LongPath(marker)).FirstOrDefault(line => !string.IsNullOrWhiteSpace(line))?.Trim() ?? string.Empty;
        string journal = string.IsNullOrEmpty(updateBackupRoot) ? string.Empty : Path.Combine(updateBackupRoot, UpdateJournalName);
        if (journal.Length == 0 || !File.Exists(LongPath(journal)))
            return new List<string> { "The journal of the interrupted update was not found: " + (journal.Length == 0 ? marker : journal) };

        var backedUp = new List<string>();
        var created = new List<string>();
        foreach (string line in File.ReadAllLines(LongPath(journal)))
        {
            if (line.StartsWith("backup_files_root=", StringComparison.Ordinal)) backupFolder = line.Substring("backup_files_root=".Length);
            else if (line.StartsWith("backed_up=", StringComparison.Ordinal)) backedUp.Add(line.Substring("backed_up=".Length));
            else if (line.StartsWith("creates=", StringComparison.Ordinal)) created.Add(GetPathInsideRoot(installRoot, line.Substring("creates=".Length)));
        }
        if (backupFolder.Length == 0) return new List<string> { "The journal of the interrupted update names no backup: " + journal };

        List<string> unrestored = RollBackFiles(backupFolder, installRoot, created, backedUp);
        if (unrestored.Count == 0) EndUpdateJournal(installRoot);
        return unrestored;
    }

    // Written to a new file first, flushed to the disk, then moved over the old one: a cut-off write leaves the old file
    // or none, never half of the new one.
    private static void WriteDurably(string path, IEnumerable<string> lines)
    {
        string temporary = path + ".tmp";
        using (var stream = new FileStream(LongPath(temporary), FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream))
        {
            foreach (string line in lines) writer.WriteLine(line);
            writer.Flush();
            stream.Flush(true);
        }
        File.Move(LongPath(temporary), LongPath(path), true);
    }

    internal static void CopyPayload(string payloadRoot, string installRoot, List<string> createdFiles)
    {
        foreach (string sourceFile in GetFilesRecursive(payloadRoot))
        {
            string relativePath = GetRelativePath(payloadRoot, sourceFile);
            if (IsPreserved(relativePath)
                || string.Equals(relativePath, ManagedFilesManifestName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string destinationFile = GetPathInsideRoot(installRoot, relativePath);
            CreateDirectoryFor(destinationFile);
            if (!File.Exists(LongPath(destinationFile)))
            {
                createdFiles.Add(destinationFile);
            }

            ReplaceFileWhole(sourceFile, destinationFile);
        }
    }

    /// <summary>
    /// Puts a copy of <paramref name="sourceFile"/> at <paramref name="destinationFile"/> without ever writing into the
    /// file there (pre-release review): the copy is written beside it under <see cref="ReplacementSuffix"/>, flushed to
    /// the disk, and then renamed over it in one step. Cut off at any point, the file there is the old one or the new
    /// one, whole, never part of each, so the launcher that puts an update back can always start. A leftover copy is
    /// removed by the rollback and by <see cref="RecoverInterruptedUpdate"/>.
    /// </summary>
    internal static void ReplaceFileWhole(string sourceFile, string destinationFile)
    {
        string replacement = destinationFile + ReplacementSuffix;
        try
        {
            File.Copy(LongPath(sourceFile), LongPath(replacement), true);
            using (var stream = new FileStream(LongPath(replacement), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                stream.Flush(true);
            }
            if (!MoveFileExW(LongPath(replacement), LongPath(destinationFile), MoveFileReplaceExisting | MoveFileWriteThrough))
            {
                throw new IOException("Could not replace " + destinationFile + ": " + new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);
            }
        }
        catch
        {
            try
            {
                if (File.Exists(LongPath(replacement))) File.Delete(LongPath(replacement));
            }
            catch
            {
                // Left for the next rollback or recovery to remove.
            }
            throw;
        }
    }

    // Copies this update was writing beside its own files when it was cut off: the file beside each is whole, so they
    // only go. Copies beside any other file are not this update's and stay.
    private static void DeleteLeftoverReplacements(IEnumerable<string> ownFiles, List<string> unrestored)
    {
        foreach (string file in ownFiles.Select(own => own + ReplacementSuffix).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (File.Exists(LongPath(file))) File.Delete(LongPath(file));
            }
            catch (Exception ex)
            {
                unrestored.Add(file + " (" + ex.Message + ")");
            }
        }
    }

    internal static HashSet<string> BuildPayloadManagedFileSet(string payloadRoot)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string sourceFile in GetFilesRecursive(payloadRoot))
        {
            string relativePath = GetRelativePath(payloadRoot, sourceFile);
            if (!IsPreserved(relativePath)
                && !string.Equals(relativePath, ManagedFilesManifestName, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(relativePath);
            }
        }
        result.Add(ManagedFilesManifestName);
        return result;
    }

    internal static HashSet<string> ReadManagedFileSet(string installRoot)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string manifestPath = Path.Combine(installRoot, ManagedFilesManifestName);
        if (!File.Exists(LongPath(manifestPath)))
        {
            return result;
        }

        foreach (string rawLine in File.ReadAllLines(LongPath(manifestPath)))
        {
            // Manifests written with "/" must compare equal to payload paths; otherwise every file in a
            // subfolder looks obsolete and is deleted after the copy.
            string relativePath = rawLine.Trim().Replace('/', Path.DirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(relativePath))
            {
                continue;
            }
            GetPathInsideRoot(installRoot, relativePath);
            result.Add(relativePath);
        }
        return result;
    }

    internal static void WriteManagedFileSet(string installRoot, IEnumerable<string> managedFiles, List<string> createdFiles)
    {
        string manifestPath = Path.Combine(installRoot, ManagedFilesManifestName);
        if (!File.Exists(LongPath(manifestPath)))
        {
            createdFiles.Add(manifestPath);
        }
        File.WriteAllLines(LongPath(manifestPath), managedFiles.OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
    }

    internal static void DeleteObsoleteManagedFiles(string installRoot, IEnumerable<string> obsoleteManagedFiles)
    {
        foreach (string relativePath in obsoleteManagedFiles)
        {
            string installedFile = GetPathInsideRoot(installRoot, relativePath);
            if (File.Exists(LongPath(installedFile)))
            {
                File.Delete(LongPath(installedFile));
            }
        }
    }

    internal static void RestorePreservedConfiguration(string backupRoot, string installRoot)
    {
        foreach (string preservedPath in PreservedRelativePaths)
        {
            string backupFile = GetPathInsideRoot(backupRoot, preservedPath);
            if (!File.Exists(LongPath(backupFile)))
            {
                continue;
            }

            string destinationFile = GetPathInsideRoot(installRoot, preservedPath);
            CreateDirectoryFor(destinationFile);
            ReplaceFileWhole(backupFile, destinationFile);
        }
    }

    /// <summary>
    /// Removes the files the update added and copies every backed-up file back. Each file is tried on its own, so one
    /// locked file does not stop the rest; returns the files that could not be put back (empty when all were).
    /// </summary>
    /// <summary>
    /// Deletes the files the update created and puts back each file in <paramref name="backedUpFiles"/>. Returns what
    /// could not be put back, a backup that is missing or unreadable included; only an empty list means the install is
    /// as it was. Every file is tried even after one fails.
    /// </summary>
    internal static List<string> RollBackFiles(string backupRoot, string installRoot, List<string> createdFiles, IReadOnlyCollection<string> backedUpFiles)
    {
        var unrestored = new List<string>();
        foreach (string createdFile in createdFiles)
        {
            try
            {
                if (File.Exists(LongPath(createdFile)))
                {
                    File.Delete(LongPath(createdFile));
                }
            }
            catch (Exception ex)
            {
                unrestored.Add(createdFile + " (" + ex.Message + ")");
            }
        }

        foreach (string relativePath in backedUpFiles)
        {
            string destinationFile = relativePath;
            try
            {
                destinationFile = GetPathInsideRoot(installRoot, relativePath);
                string backupFile = GetPathInsideRoot(backupRoot, relativePath);
                if (!File.Exists(LongPath(backupFile)))
                {
                    unrestored.Add(destinationFile + " (backup missing: " + backupFile + ")");
                    continue;
                }

                // A file the update never changed (its copy failed, or it is preserved configuration) needs nothing,
                // even when another program holds it open.
                if (SameFileContent(backupFile, destinationFile))
                {
                    continue;
                }

                CreateDirectoryFor(destinationFile);
                ReplaceFileWhole(backupFile, destinationFile);
            }
            catch (Exception ex)
            {
                unrestored.Add(destinationFile + " (" + ex.Message + ")");
            }
        }

        // Only the copies this update could have been writing: those beside its own files (PR #204 re-review).
        var ownFiles = new List<string>(createdFiles);
        foreach (string relativePath in backedUpFiles)
        {
            try
            {
                ownFiles.Add(GetPathInsideRoot(installRoot, relativePath));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)
            {
                // Already named above.
            }
        }
        DeleteLeftoverReplacements(ownFiles, unrestored);

        return unrestored;
    }

    private static bool SameFileContent(string left, string right)
    {
        try
        {
            var leftInfo = new FileInfo(LongPath(left));
            var rightInfo = new FileInfo(LongPath(right));
            return rightInfo.Exists && leftInfo.Length == rightInfo.Length
                && File.ReadAllBytes(LongPath(left)).SequenceEqual(File.ReadAllBytes(LongPath(right)));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static string RollbackMessage(bool english, bool restored, string backupFilesRoot, List<string> unrestored, string error)
    {
        if (restored)
        {
            return english
                ? "The local update failed. The previous version and configuration were restored.\n\n" + error
                : "本地更新失败，已恢复上一版本和现有配置。\n\n" + error;
        }

        const int shown = 8;
        string files = string.Join("\n", unrestored.Take(shown));
        if (unrestored.Count > shown)
        {
            files += english ? "\n... and " + (unrestored.Count - shown) + " more" : "\n……另有 " + (unrestored.Count - shown) + " 个";
        }

        return english
            ? "The local update failed, and these files could not be restored. The app may now mix the old and new versions: do not start it. Copy them back from the backup folder, or reinstall.\n\nBackup folder: " + backupFilesRoot + "\n\n" + files + "\n\n" + error
            : "本地更新失败，以下文件未能恢复。程序现在可能混有新旧两个版本，请先不要启动。请从备份文件夹把它们复制回去，或重新安装。\n\n备份文件夹：" + backupFilesRoot + "\n\n" + files + "\n\n" + error;
    }

    internal static bool IsPreserved(string relativePath)
    {
        return PreservedRelativePaths.Any(path => string.Equals(path, relativePath, StringComparison.OrdinalIgnoreCase))
            || PreservedDirectoryPrefixes.Any(prefix => relativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            || IsRuntimeWorkFile(Path.GetFileName(relativePath));
    }

    // What the app writes beside its settings (a damaged file kept aside, a write or a restore in progress) and the
    // download of an update: never the app's own files, so an update neither lists nor deletes them, as
    // scripts/release-file-policy.ps1 never packages them (external review P2-36).
    private static readonly string[] RuntimeStateNames = { "config.ini.", "beta-shell.json.", "copy-review-pending.json." };
    private static readonly string[] RuntimeWorkKinds = { "unreadable-", "tmp-", "restore-" };

    private static bool IsRuntimeWorkFile(string fileName)
    {
        if (fileName.EndsWith(".download", StringComparison.OrdinalIgnoreCase)) return true;
        foreach (string name in RuntimeStateNames)
        {
            if (!fileName.StartsWith(name, StringComparison.OrdinalIgnoreCase)) continue;
            string suffix = fileName.Substring(name.Length);
            if (RuntimeWorkKinds.Any(kind => suffix.StartsWith(kind, StringComparison.OrdinalIgnoreCase))) return true;
        }
        return false;
    }

    internal static string GetRelativePath(string root, string path)
    {
        string normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string normalizedPath = Path.GetFullPath(path);
        if (!normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Path is outside the expected root.");
        }

        return normalizedPath.Substring(normalizedRoot.Length);
    }

    internal static string GetPathInsideRoot(string root, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            throw new InvalidDataException("A managed file path is invalid.");
        }

        string normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string normalizedPath = Path.GetFullPath(Path.Combine(root, relativePath));
        if (!normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("A managed file path is outside the installation root.");
        }
        return normalizedPath;
    }

    private static void DeleteDirectoryTreeSafely(string path)
    {
        path = LongPath(path);
        if (!Directory.Exists(path))
        {
            return;
        }

        FileAttributes rootAttributes = File.GetAttributes(path);
        if ((rootAttributes & FileAttributes.ReparsePoint) != 0)
        {
            Directory.Delete(path, false);
            return;
        }

        // Entries of a prefixed directory are prefixed too, so recursion stays long-path safe.
        foreach (FileSystemInfo entry in new DirectoryInfo(path).GetFileSystemInfos())
        {
            FileAttributes attributes = entry.Attributes;
            if ((attributes & FileAttributes.Directory) != 0)
            {
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    Directory.Delete(LongPath(entry.FullName), false);
                }
                else
                {
                    DeleteDirectoryTreeSafely(entry.FullName);
                }
            }
            else
            {
                File.Delete(LongPath(entry.FullName));
            }
        }

        Directory.Delete(path, false);
    }
}

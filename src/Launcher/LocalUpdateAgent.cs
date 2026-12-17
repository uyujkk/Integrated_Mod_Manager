using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("Integrated Mod Manager Local Update Agent")]
[assembly: AssemblyDescription("Installs a downloaded Integrated Mod Manager release after the user confirms the update.")]
[assembly: AssemblyCompany("uyujkk")]
[assembly: AssemblyProduct("Integrated Mod Manager")]
[assembly: AssemblyCopyright("Copyright (c) 2026 uyujkk")]
[assembly: AssemblyVersion("4.9.0.0")]
[assembly: AssemblyFileVersion("4.9.0.0")]
[assembly: AssemblyInformationalVersion("4.9.0")]
#if UPDATE_AGENT_TESTS
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("IntegratedModManager.UpdateAgent.Tests")]
#endif

internal static class LocalUpdateAgent
{
    private const uint MessageBoxIconError = 0x10;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

    private const string ManagedFilesManifestName = ".managed-files.txt";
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
            BackupFilesThatWillBeReplaced(payloadRoot, installRoot, backupFilesRoot, obsoleteManagedFiles, backedUpFiles);
            CopyPayload(payloadRoot, installRoot, createdFiles);
            DeleteObsoleteManagedFiles(installRoot, obsoleteManagedFiles);
            WriteManagedFileSet(installRoot, newManagedFiles, createdFiles);
            RestorePreservedConfiguration(backupFilesRoot, installRoot);
            WriteUpdateBackupManifest(updateBackupRoot, installRoot, expectedVersion, createdFiles);

            Process launcherProcess = Process.Start(new ProcessStartInfo
            {
                FileName = launcherPath,
                WorkingDirectory = installRoot,
                UseShellExecute = true
            });
            if (launcherProcess == null || !WaitForUpdatedRuntimeStart(installRoot, TimeSpan.FromSeconds(12)))
            {
                throw new InvalidOperationException("The updated application did not start within 12 seconds.");
            }

            // The new version is running: from here nothing may roll it back.
            RecordUpdateSuccess(installRoot, packagePath, updateBackupsRoot, updateBackupRoot);
            return 0;
        }
        catch (Exception ex)
        {
            // Only an empty list means the install is back as it was; anything left is named, never reported as restored
            // (core review of c11cd84, finding 05).
            List<string> unrestored;
            try
            {
                unrestored = RollBackFiles(backupFilesRoot, installRoot, createdFiles, backedUpFiles);
            }
            catch (Exception rollbackError)
            {
                unrestored = new List<string> { rollbackError.Message };
            }

            bool restored = unrestored.Count == 0;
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

            // A half-restored install may mix old and new files: it is not started again.
            if (restored)
            {
                TryRestartExistingApplication(launcherPath, installRoot);
            }

            ShowError(RollbackMessage(english, restored, backupFilesRoot, unrestored, ex.Message), english ? "Update Failed" : "更新失败");
            return 1;
        }
        finally
        {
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

    private static bool WaitForUpdatedRuntimeStart(string installRoot, TimeSpan timeout)
    {
        string expectedRuntime = Path.GetFullPath(Path.Combine(installRoot, "WinUI3", "ModFolderCopier.WinUI.exe"));
        DateTime deadline = DateTime.UtcNow.Add(timeout);
        while (DateTime.UtcNow < deadline)
        {
            foreach (Process process in Process.GetProcessesByName("ModFolderCopier.WinUI"))
            {
                try
                {
                    using (process)
                    {
                        string processPath = process.MainModule == null ? string.Empty : process.MainModule.FileName;
                        if (string.Equals(Path.GetFullPath(processPath), expectedRuntime, StringComparison.OrdinalIgnoreCase))
                        {
                            Thread.Sleep(3000);
                            return !process.HasExited;
                        }
                    }
                }
                catch
                {
                    process.Dispose();
                }
            }

            Thread.Sleep(250);
        }

        return false;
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

            File.Copy(LongPath(sourceFile), LongPath(destinationFile), true);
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
            File.Copy(LongPath(backupFile), LongPath(destinationFile), true);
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
                File.Copy(LongPath(backupFile), LongPath(destinationFile), true);
            }
            catch (Exception ex)
            {
                unrestored.Add(destinationFile + " (" + ex.Message + ")");
            }
        }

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

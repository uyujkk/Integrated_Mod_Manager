using System.IO.Compression;
using System.Security.Cryptography;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Eff;

/// <param name="Backup">Where the files that were replaced are kept; null when none was.</param>
/// <param name="Replaced">Their paths in the game folder.</param>
public sealed record EffInstallResult(string? Backup, IReadOnlyList<string> Replaced);

/// <summary>The game, or something else, holds one of the files.</summary>
public sealed class EffFilesInUseException(string file, Exception inner) : IOException("In use: " + file, inner);

/// <summary>
/// Puts EFF's loader package beside the game, on the user's click. The user's eff.ini and everything in plugin\mods stay,
/// files that are replaced are kept, and when one file cannot be written the others are put back.
/// </summary>
public static class EffInstaller
{
    private const long MaxTotalBytes = 256L * 1024 * 1024;
    private const string ModsPrefix = "plugin/mods/";
    private static readonly string[] Needed = ["plugin/eff.dll", "vulkan-1.dll", "d3dcompiler_47.dll"];

    /// <summary>The version of the EFF that is in the game folder; null when there is none or it names none.</summary>
    public static Version? InstalledVersion(string gameFolder)
    {
        string dll = Path.Combine(gameFolder, "plugin", "eff.dll");
        try { return File.Exists(dll) && Version.TryParse(System.Diagnostics.FileVersionInfo.GetVersionInfo(dll).ProductVersion, out Version? version) ? version : null; }
        catch (IOException) { return null; }
    }

    public static EffInstallResult Install(string package, string gameFolder, string backupRoot)
    {
        if (!File.Exists(Path.Combine(gameFolder, EffInstallation.GameExecutable))) throw new DirectoryNotFoundException("Not the game's folder: " + gameFolder);
        if (EffInstallation.IsRunning(Path.Combine(gameFolder, "plugin", EffStateEngine.AnchorFileName))) throw new EffFilesInUseException("eff.dll", new IOException("The game runs with EFF."));
        using ZipArchive zip = ZipFile.OpenRead(package);
        (string Relative, ZipArchiveEntry Entry)[] files = Files(zip);

        string? backup = null;
        var staged = new List<(string Relative, string Target, string New)>();
        var done = new List<(string Target, string? Old)>();
        var replaced = new List<string>();
        try
        {
            foreach ((string relative, ZipArchiveEntry entry) in files)
            {
                string target = PathSafety.ResolveInsideDirectory(gameFolder, relative.Replace('/', '\\'));
                if (File.Exists(target) && (IsUsers(relative) || Same(target, entry))) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string fresh = target + ".imm-new";
                staged.Add((relative, target, fresh));
                entry.ExtractToFile(fresh, overwrite: true);
            }
            // Before the first change, so a running game stops the install as a whole.
            foreach ((string relative, string target, _) in staged.Where(file => File.Exists(file.Target)))
            {
                try { using var probe = new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException ex) { throw new EffFilesInUseException(relative, ex); }
            }
            foreach ((string relative, string target, string fresh) in staged)
            {
                string? old = null;
                if (File.Exists(target))
                {
                    backup ??= Directory.CreateDirectory(Path.Combine(backupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmssfff", System.Globalization.CultureInfo.InvariantCulture))).FullName;
                    old = Path.Combine(backup, relative.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(old)!);
                    File.Copy(target, old);
                    replaced.Add(relative.Replace('/', '\\'));
                }
                File.Move(fresh, target, overwrite: true);
                done.Add((target, old));
            }
        }
        catch
        {
            foreach ((string target, string? old) in done)
            {
                if (old is null) File.Delete(target);
                else File.Copy(old, target, overwrite: true);
            }
            throw;
        }
        finally
        {
            foreach ((_, _, string fresh) in staged) File.Delete(fresh);
        }
        var mods = new DirectoryInfo(Path.Combine(gameFolder, "plugin", "mods"));
        // A link stays whatever it leads to: the setup shows a broken one and what can be done.
        if (!mods.Exists && mods.LinkTarget is null) mods.Create();
        return new(backup, replaced);
    }

    // Everything in the package has a known place; one that is laid out differently is not guessed at.
    private static (string, ZipArchiveEntry)[] Files(ZipArchive zip)
    {
        var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            if (name.EndsWith('/')) continue;
            bool known = Needed.Contains(name, StringComparer.OrdinalIgnoreCase)
                || (name.StartsWith("plugin/", StringComparison.OrdinalIgnoreCase) && !name.StartsWith(ModsPrefix, StringComparison.OrdinalIgnoreCase));
            if (!known || name.Split('/').Any(part => part is "" or "." or ".." || part.Contains(':')) || (total += entry.Length) > MaxTotalBytes || !files.TryAdd(name, entry))
                throw new InvalidDataException("Not EFF's loader package: " + entry.FullName);
        }
        if (Needed.FirstOrDefault(name => !files.ContainsKey(name)) is { } missing) throw new InvalidDataException("EFF's loader package has no " + missing);
        return [.. files.Select(pair => (pair.Key, pair.Value))];
    }

    private static bool IsUsers(string relative) => string.Equals(relative, "plugin/" + EffStateEngine.AnchorFileName, StringComparison.OrdinalIgnoreCase);

    private static bool Same(string target, ZipArchiveEntry entry)
    {
        if (new FileInfo(target).Length != entry.Length) return false;
        try
        {
            using var there = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using Stream wanted = entry.Open();
            return SHA256.HashData(there).AsSpan().SequenceEqual(SHA256.HashData(wanted));
        }
        catch (IOException) { return false; }
    }
}

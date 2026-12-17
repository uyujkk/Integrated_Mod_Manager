using System.Text.Json;
using IntegratedModManager.Core.Configuration;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Where beta-shell.json and config.ini live and how they are read and written, with the backup
/// copies that restore a damaged file. The window still decides what goes into them.
/// </summary>
internal sealed class ShellConfigService(string baseDirectory)
{
    private readonly ConfigurationFileStore _files = new(Path.Combine(baseDirectory, "backups", "config"));

    public string ConfigPath { get; } = Path.Combine(baseDirectory, "config.ini");
    public string ShellConfigPath { get; } = Path.Combine(baseDirectory, "beta-shell.json");

    /// <summary>Review marks that could not be saved with beta-shell.json (see <see cref="IntegratedModManager.Core.Deployment.CopyReviewJournal"/>).</summary>
    public string CopyReviewJournalPath { get; } = Path.Combine(baseDirectory, IntegratedModManager.Core.Deployment.CopyReviewJournal.FileName);

    /// <summary>Unknown keys of beta-shell.json, written back unchanged so newer settings survive.</summary>
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    // Neither file exists only on a first install; upgrades keep them, and with them the user's language.
    // Settings files that are missing but have backups were lost, not never written (external review P2-31).
    public bool IsFirstInstall => !File.Exists(ConfigPath) && !File.Exists(ShellConfigPath) && !HasBackup(ConfigPath) && !HasBackup(ShellConfigPath);

    /// <summary>See <see cref="ConfigurationFileStore.HasBackup"/>.</summary>
    public bool HasBackup(string filePath) => _files.HasBackup(filePath);

    /// <summary>The file's text, or its latest valid backup when the file is damaged.</summary>
    public string Read(string filePath, Func<string, bool> validator, out bool restoredFromBackup) =>
        Read(filePath, validator, out restoredFromBackup, out _);

    /// <param name="damagedCopy">When a backup was restored, the copy of what the damaged file held.</param>
    public string Read(string filePath, Func<string, bool> validator, out bool restoredFromBackup, out string? damagedCopy)
    {
        ConfigurationReadResult result = _files.Read(filePath, validator);
        restoredFromBackup = result.RestoredFromBackup;
        damagedCopy = result.DamagedCopy;
        return result.Text;
    }

    public void Write(string filePath, string content) => _files.Write(filePath, content);

    /// <summary>See <see cref="ConfigurationFileStore.PreserveUnreadable"/>.</summary>
    public string? PreserveUnreadable(string filePath) => _files.PreserveUnreadable(filePath);
}

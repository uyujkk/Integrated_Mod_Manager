using System.Security.Cryptography;
using System.Text.Json;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Deployment;

/// <param name="Put">The user's files now in the copy, relative to the Mod.</param>
/// <param name="NotPut">Files the user had changed whose original in the library is another one now; they stay kept.</param>
public sealed record CopiedSettingsResult(IReadOnlyList<string> Put, IReadOnlyList<string> NotPut);

/// <summary>
/// What the user changed in the copy of a Mod that a loader reads. A copy is taken away when its Mod is disabled, and the
/// next one comes from the library again, so the INI files changed in between, and the state.ini EFF writes, would be
/// lost with it. They are kept here by repository and Mod, and go into the next copy.
/// <para>
/// A changed file goes back only over the same original it was made from: over an updated Mod it could break it. A
/// state.ini holds values by name, which EFF checks itself, so it goes back to the Mod with the same id.
/// </para>
/// </summary>
public sealed class CopiedModSettings(string folder)
{
    private const string IndexName = "settings.json";
    private const string FilesFolder = "files";
    private const long MaxBytes = 4 * 1024 * 1024;
    private const int MaxFiles = 2000;

    public string Folder { get; } = folder;

    private sealed class Index
    {
        /// <summary>The library's INI files as last copied in: path in the Mod, content hash.</summary>
        public Dictionary<string, string> Placed { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The user's files kept here: path in the Mod, hash of the original each was made from; empty when there was none.</summary>
        public Dictionary<string, string> Kept { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Notes what a copy fresh from the library holds, then puts the user's kept files into it. Called on the unfinished
    /// copy, before it is at the loader.
    /// </summary>
    public CopiedSettingsResult PutInto(string repositoryId, string modRelativePath, string preparedFolder)
    {
        string home = Home(repositoryId, modRelativePath);
        Index index = Read(home);
        index.Placed = SettingFiles(preparedFolder).Where(file => !EffStateEngine.IsStateOfAMod(file))
            .ToDictionary(file => Path.GetRelativePath(preparedFolder, file), Hash, StringComparer.OrdinalIgnoreCase);
        List<string> put = [], notPut = [];
        foreach ((string relative, string original) in index.Kept)
        {
            string kept = PathSafety.ResolveInsideDirectory(Path.Combine(home, FilesFolder), relative);
            string target = PathSafety.ResolveInsideDirectory(preparedFolder, relative);
            if (!File.Exists(kept)) continue;
            bool fits = string.Equals(Path.GetFileName(relative), EffStateEngine.StateFileName, StringComparison.OrdinalIgnoreCase) && original.Length == 0
                ? Path.GetDirectoryName(target) is { } root && (EffModManifest.Read(root) is not { } manifest || EffStateEngine.BelongsTo(kept, manifest.Id))
                    && Directory.Exists(root)
                : index.Placed.GetValueOrDefault(relative, string.Empty) == original && Directory.Exists(Path.GetDirectoryName(target));
            if (fits) File.Copy(kept, target, overwrite: true);
            (fits ? put : notPut).Add(relative);
        }
        if (index.Placed.Count > 0 || index.Kept.Count > 0) Write(home, index);
        return new(put, notPut);
    }

    /// <summary>
    /// Keeps what the user changed in the copy that is about to go. A file that is the library's again is no longer kept;
    /// one kept earlier that did not fit the present copy stays. Returns how many files are kept from this copy.
    /// </summary>
    public int Keep(string repositoryId, string modRelativePath, string deployedFolder)
    {
        // A link is the library itself: nothing in it goes away.
        if (!Directory.Exists(deployedFolder) || DirectoryLinkDeployment.IsDirectoryLink(deployedFolder)) return 0;
        string home = Home(repositoryId, modRelativePath);
        Index index = Read(home);
        int count = 0;
        foreach (string file in SettingFiles(deployedFolder))
        {
            string relative = Path.GetRelativePath(deployedFolder, file);
            string original = string.Empty;
            if (!EffStateEngine.IsStateOfAMod(file))
            {
                // Copied in before this was noted: what is the user's and what an older version's cannot be told apart.
                if (index.Placed.Count == 0) continue;
                original = index.Placed.GetValueOrDefault(relative, string.Empty);
                if (Hash(file) == original)
                {
                    if (index.Kept.TryGetValue(relative, out string? madeFrom) && madeFrom == original) Drop(home, index, relative);
                    continue;
                }
            }
            string target = PathSafety.ResolveInsideDirectory(Path.Combine(home, FilesFolder), relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
            index.Kept[relative] = original;
            count++;
        }
        if (count > 0 || File.Exists(Path.Combine(home, IndexName))) Write(home, index);
        return count;
    }

    /// <summary>Where a Mod's kept files are, to show them.</summary>
    public string FilesOf(string repositoryId, string modRelativePath) => Path.Combine(Home(repositoryId, modRelativePath), FilesFolder);

    /// <summary>A character's folder has a new name: what is kept for its Mods goes along.</summary>
    public void RenameCharacter(string repositoryId, string oldName, string newName)
    {
        string from = Home(repositoryId, oldName), to = Home(repositoryId, newName);
        if (Directory.Exists(from) && (string.Equals(from, to, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(to))) Directory.Move(from, to);
    }

    private string Home(string repositoryId, string relative) => PathSafety.ResolveInsideDirectory(Folder, Path.Combine(repositoryId, relative));

    private static IEnumerable<string> SettingFiles(string folder) => Directory.EnumerateFiles(folder, "*.ini", new EnumerationOptions
        { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
        .Where(file => file.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) && new FileInfo(file).Length <= MaxBytes).Take(MaxFiles).ToArray();

    private static string Hash(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void Drop(string home, Index index, string relative)
    {
        index.Kept.Remove(relative);
        File.Delete(PathSafety.ResolveInsideDirectory(Path.Combine(home, FilesFolder), relative));
    }

    private static Index Read(string home)
    {
        try
        {
            string path = Path.Combine(home, IndexName);
            Index? read = File.Exists(path) ? JsonSerializer.Deserialize<Index>(File.ReadAllText(path)) : null;
            return read is null ? new() : new()
            {
                Placed = new(read.Placed ?? [], StringComparer.OrdinalIgnoreCase),
                Kept = new(read.Kept ?? [], StringComparer.OrdinalIgnoreCase)
            };
        }
        catch (JsonException) { return new(); }
    }

    private static void Write(string home, Index index)
    {
        Directory.CreateDirectory(home);
        string path = Path.Combine(home, IndexName), temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(index, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, overwrite: true);
    }
}

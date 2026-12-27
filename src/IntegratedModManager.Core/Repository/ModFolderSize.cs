namespace IntegratedModManager.Core.Repository;

/// <summary>
/// How many files a Mod has and how large they are, its inner folders included. The scan lists the outermost files only,
/// while most Mods keep their models and textures further in.
/// </summary>
public readonly record struct ModFolderSize(int Files, long Bytes)
{
    // What a link leads to is not the Mod's own.
    private static readonly EnumerationOptions Everything = new()
    { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    public static ModFolderSize Of(string folder)
    {
        var root = new DirectoryInfo(folder);
        if (!root.Exists) return default;
        int files = 0;
        long bytes = 0;
        foreach (FileInfo file in root.EnumerateFiles("*", Everything))
        {
            files++;
            bytes += file.Length;
        }
        return new(files, bytes);
    }
}

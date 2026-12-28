namespace IntegratedModManager.Core.Infrastructure;

/// <summary>
/// Renames a folder within its drive, also while another program has files in it open. Windows never renames a folder with
/// an open file below it, even when the program shares the file for renaming, as EFF does with the textures of a character
/// it has loaded. Such a folder is moved file by file.
/// </summary>
public static class FolderMove
{
    public static void Move(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && CanMoveFiles(from, to))
        {
            MoveFiles(from, to);
        }
    }

    // Links move as themselves or not at all.
    private static bool CanMoveFiles(string from, string to)
        => Directory.Exists(from) && !Directory.Exists(to) && !File.Exists(to)
            && (File.GetAttributes(from) & FileAttributes.ReparsePoint) == 0
            && string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase);

    // All or nothing: a file that stays, for a program that shares nothing, puts the others back.
    private static void MoveFiles(string from, string to)
    {
        (List<string> directories, List<string> files) = SafeDirectoryTree.Inspect(from);
        var moved = new List<(string From, string To)>();
        try
        {
            Directory.CreateDirectory(to);
            foreach (string directory in directories) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, directory)));
            foreach (string file in files)
            {
                string target = Path.Combine(to, Path.GetRelativePath(from, file));
                File.Move(file, target);
                moved.Add((file, target));
            }
            // Only empty ones: a file that came meanwhile stops this.
            RemoveEmpty(from, directories);
        }
        catch
        {
            foreach (string directory in directories.Prepend(from)) Directory.CreateDirectory(directory);
            foreach ((string back, string target) in Enumerable.Reverse(moved)) File.Move(target, back);
            if (Directory.Exists(to)) RemoveEmpty(to, directories.Select(directory => Path.Combine(to, Path.GetRelativePath(from, directory))).Where(Directory.Exists));
            throw;
        }
    }

    // The deepest first.
    private static void RemoveEmpty(string root, IEnumerable<string> directories)
    {
        foreach (string directory in directories.OrderByDescending(path => path.Length)) Directory.Delete(directory, false);
        Directory.Delete(root, false);
    }
}

namespace IntegratedModManager.Core.Repository;

/// <summary>Where an imported cover ended up.</summary>
/// <param name="SavedPath">The cover the Mod now shows.</param>
/// <param name="NotRemoved">Earlier imported covers that could not be removed; the new cover is in place regardless.</param>
public sealed record ModCoverImportResult(string SavedPath, IReadOnlyList<string> NotRemoved);

/// <summary>
/// Puts a picture in a Mod folder as its cover without ever losing the picture or the cover it had (main review P1-06).
/// A showcase image already at the top of the Mod folder is used where it is. Any other picture is copied to a
/// temporary file in the Mod folder first and moved over the cover only once the copy is complete, so a failed copy
/// leaves the old cover as it was. Only then are earlier covers of the app's own naming (<c>preview.*</c>) removed; the
/// picture just imported, images the Mod's .ini files use, and the Mod's own cover, thumbnail or image files stay.
/// </summary>
public static class ModCoverImport
{
    private const string TemporaryPrefix = ".imm-cover-";
    private const string ImportedStem = "preview";

    public static ModCoverImportResult Import(string modFolder, string imagePath, IReadOnlyCollection<string> imageExtensions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(imageExtensions);
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modFolder));
        string source = Path.GetFullPath(imagePath);
        string extension = Path.GetExtension(source).ToLowerInvariant();
        if (!imageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Not an image file: " + source);
        if (!File.Exists(source)) throw new FileNotFoundException("The image does not exist: " + source, source);

        Directory.CreateDirectory(folder);
        HashSet<string> iniReferenced = ModPreviewImagePolicy.CollectIniReferencedImagePaths(folder, imageExtensions);

        // A showcase image of the Mod itself is the cover as it is: nothing is copied over it or removed.
        if (string.Equals(Path.GetDirectoryName(source), folder, StringComparison.OrdinalIgnoreCase)
            && ModPreviewImagePolicy.GetPreviewCandidates([source], imageExtensions, iniReferenced).Count == 1)
            return new ModCoverImportResult(source, []);

        string target = ModPreviewImagePolicy.ChooseImportPreviewFilePath(folder, extension, iniReferenced);
        if (!string.Equals(target, source, StringComparison.OrdinalIgnoreCase))
        {
            string temporary = Path.Combine(folder, TemporaryPrefix + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.Copy(source, temporary, overwrite: false);
                if (new FileInfo(temporary).Length != new FileInfo(source).Length)
                    throw new IOException("The image was not copied in full: " + source);
                File.Move(temporary, target, overwrite: true);
            }
            finally
            {
                TryDelete(temporary);
            }
        }

        var notRemoved = new List<string>();
        foreach (string file in Directory.GetFiles(folder))
        {
            if (string.Equals(file, target, StringComparison.OrdinalIgnoreCase)
                || string.Equals(file, source, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetFileNameWithoutExtension(file), ImportedStem, StringComparison.OrdinalIgnoreCase)
                || !imageExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)
                || ModPreviewImagePolicy.IsIniReferencedPath(file, iniReferenced))
                continue;
            if (!TryDelete(file)) notRemoved.Add(file);
        }
        return new ModCoverImportResult(target, notRemoved);
    }

    private static bool TryDelete(string file)
    {
        try
        {
            if (File.Exists(file)) File.Delete(file);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

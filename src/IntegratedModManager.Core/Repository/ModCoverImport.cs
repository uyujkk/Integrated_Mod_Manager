namespace IntegratedModManager.Core.Repository;

/// <summary>Where an imported cover ended up.</summary>
/// <param name="SavedPath">The cover the Mod now shows.</param>
public sealed record ModCoverImportResult(string SavedPath);

/// <summary>
/// Puts a picture in a Mod folder as its cover without ever losing the picture or any file the Mod had (main review
/// P1-06). A showcase image already at the top of the Mod folder is used where it is. Any other picture is copied to a
/// temporary file in the Mod folder and, once complete, moved to a new file of the app's own naming
/// (<c>preview-imm-xxxxxxxx.ext</c>) that did not exist before: no file of the Mod is ever overwritten, and none is
/// removed. Which picture is shown is not a record of which files the app wrote, so earlier covers stay (review of
/// #202); the page shows the new one as the Mod's chosen cover.
/// </summary>
public static class ModCoverImport
{
    private const string TemporaryPrefix = ".imm-cover-";
    private const string ImportedPrefix = "preview-imm-";
    private const int ImportedIdLength = 8;

    /// <param name="modFolder">The Mod folder.</param>
    /// <param name="imagePath">The picture chosen.</param>
    /// <param name="imageExtensions">The image extensions the app shows.</param>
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

        string saved;
        // A showcase image of the Mod itself is the cover as it is: nothing is copied.
        if (string.Equals(Path.GetDirectoryName(source), folder, StringComparison.OrdinalIgnoreCase)
            && ModPreviewImagePolicy.GetPreviewCandidates([source], imageExtensions, iniReferenced).Count == 1)
        {
            saved = source;
        }
        else
        {
            saved = NewImportedPath(folder, extension, iniReferenced);
            string temporary = Path.Combine(folder, TemporaryPrefix + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.Copy(source, temporary, overwrite: false);
                if (new FileInfo(temporary).Length != new FileInfo(source).Length)
                    throw new IOException("The image was not copied in full: " + source);
                // Never over a file: one that appeared at this new name meanwhile stops the import.
                File.Move(temporary, saved, overwrite: false);
            }
            finally
            {
                TryDelete(temporary);
            }
        }

        return new ModCoverImportResult(saved);
    }

    private static string NewImportedPath(string folder, string extension, IReadOnlySet<string> iniReferenced)
    {
        while (true)
        {
            string candidate = Path.Combine(folder, ImportedPrefix + Guid.NewGuid().ToString("N")[..ImportedIdLength] + extension);
            if (!File.Exists(candidate) && !Directory.Exists(candidate) && !ModPreviewImagePolicy.IsIniReferencedPath(candidate, iniReferenced))
                return candidate;
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            if (File.Exists(file)) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only the temporary copy: a name no Mod file has, which the library and the loader skip.
        }
    }
}

namespace IntegratedModManager.Core.Repository;

/// <summary>Where an imported cover ended up.</summary>
/// <param name="SavedPath">The cover the Mod now shows.</param>
/// <param name="NotRemoved">The earlier imported cover when it could not be removed; the new cover is in place regardless.</param>
public sealed record ModCoverImportResult(string SavedPath, IReadOnlyList<string> NotRemoved);

/// <summary>
/// Puts a picture in a Mod folder as its cover without ever losing the picture or any file the Mod had (main review
/// P1-06). A showcase image already at the top of the Mod folder is used where it is. Any other picture is copied to a
/// temporary file in the Mod folder and, once complete, moved to a new file of the app's own naming
/// (<c>preview-imm-xxxxxxxx.ext</c>) that did not exist before: no file of the Mod is ever overwritten. The only file
/// ever removed is the cover the app imported before, and only when the app recorded it as this Mod's cover and it has
/// the app's own naming.
/// </summary>
public static class ModCoverImport
{
    private const string TemporaryPrefix = ".imm-cover-";
    private const string ImportedPrefix = "preview-imm-";
    private const int ImportedIdLength = 8;

    /// <summary>True for a file name only <see cref="Import"/> gives: <c>preview-imm-</c>, eight hex digits, an extension.</summary>
    public static bool IsImportedCoverName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || !string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal)) return false;
        string stem = Path.GetFileNameWithoutExtension(fileName);
        return stem.Length == ImportedPrefix.Length + ImportedIdLength
            && stem.StartsWith(ImportedPrefix, StringComparison.OrdinalIgnoreCase)
            && stem[ImportedPrefix.Length..].All(char.IsAsciiHexDigit)
            && Path.GetExtension(fileName).Length > 1;
    }

    /// <param name="modFolder">The Mod folder.</param>
    /// <param name="imagePath">The picture chosen.</param>
    /// <param name="imageExtensions">The image extensions the app shows.</param>
    /// <param name="recordedCover">
    /// The file name the app recorded as this Mod's cover, if any. It is removed after the import only when it has the
    /// app's own naming (<see cref="IsImportedCoverName"/>), so it was imported here before.
    /// </param>
    public static ModCoverImportResult Import(string modFolder, string imagePath, IReadOnlyCollection<string> imageExtensions, string? recordedCover = null)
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

        var notRemoved = new List<string>();
        if (IsImportedCoverName(recordedCover))
        {
            string earlier = Path.Combine(folder, recordedCover!);
            if (!string.Equals(earlier, saved, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(earlier, source, StringComparison.OrdinalIgnoreCase)
                && !ModPreviewImagePolicy.IsIniReferencedPath(earlier, iniReferenced)
                && !TryDelete(earlier))
                notRemoved.Add(earlier);
        }
        return new ModCoverImportResult(saved, notRemoved);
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

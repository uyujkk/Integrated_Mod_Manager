using System.Text;

namespace IntegratedModManager.Core.Repository;

/// <summary>
/// Selects a real showcase preview image from a Mod folder while ignoring 3DMigoto/PBR texture assets
/// (either referenced by a Mod's .ini files or matching standard texture-map naming conventions).
/// </summary>
public static class ModPreviewImagePolicy
{
    private const int MaximumIniFiles = 200;
    private const long MaximumIniFileBytes = 2L * 1024 * 1024;

    private static readonly HashSet<string> ExactPreviewStems = new(StringComparer.OrdinalIgnoreCase)
    {
        "preview",
        "cover",
        "thumbnail",
        "thumb",
        "image",
        "showcase",
        "banner"
    };

    private static readonly string[] PreviewTokens =
    [
        "preview",
        "previews",
        "cover",
        "covers",
        "thumbnail",
        "thumbnails",
        "thumb",
        "showcase",
        "screenshot",
        "screenshots"
    ];

    private static readonly string[] ChinesePreviewKeywords =
    [
        "预览",
        "效果图",
        "封面"
    ];

    private static readonly string[] TextureMapTokens =
    [
        "diffuse",
        "lightmap",
        "normalmap",
        "metalmap",
        "metallicmap",
        "shadowramp",
        "shadowmap",
        "materialmap",
        "facemap",
        "expressionmap",
        "glowmap",
        "emissionmap",
        "emissive",
        "roughnessmap",
        "specularmap",
        "opacitymap",
        "alphamap",
        "maskmap",
        "detailmap",
        "tintmap",
        "aomap",
        "outlinemap",
        "outline",
        "albedomap",
        "texfxmask"
    ];

    /// <summary>
    /// Returns all showcase preview image candidates from <paramref name="files"/> ordered by
    /// preview priority and natural filename sequence, excluding files referenced by Mod .ini
    /// resources or matching standard 3DMigoto texture-map names.
    /// </summary>
    public static IReadOnlyList<string> GetPreviewCandidates(
        IEnumerable<string> files,
        IReadOnlyCollection<string> imageExtensions,
        IReadOnlySet<string>? iniReferencedPaths = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(imageExtensions);

        var extensions = new HashSet<string>(imageExtensions, StringComparer.OrdinalIgnoreCase);
        if (extensions.Count == 0)
        {
            return [];
        }

        var candidates = new List<(string File, int Priority, string Prefix, int TrailingNumber)>();
        foreach (string file in files)
        {
            if (TryGetPreviewCandidateStem(file, extensions, iniReferencedPaths, out string stem))
            {
                (string prefix, int trailingNumber) = SplitTrailingNumber(stem);
                candidates.Add((file, GetPreviewPriority(stem), prefix, trailingNumber));
            }
        }

        candidates.Sort(static (left, right) =>
        {
            int priority = left.Priority.CompareTo(right.Priority);
            if (priority != 0)
            {
                return priority;
            }

            int prefix = StringComparer.CurrentCultureIgnoreCase.Compare(left.Prefix, right.Prefix);
            if (prefix != 0)
            {
                return prefix;
            }

            int number = left.TrailingNumber.CompareTo(right.TrailingNumber);
            if (number != 0)
            {
                return number;
            }

            return StringComparer.CurrentCultureIgnoreCase.Compare(left.File, right.File);
        });

        return candidates.Select(item => item.File).ToList();
    }

    /// <summary>
    /// Picks the best showcase preview image from <paramref name="files"/>, honoring
    /// <paramref name="preferredFileName"/> when it matches a valid showcase candidate and
    /// falling back to the default priority order otherwise.
    /// </summary>
    public static string? SelectPreviewImage(
        IEnumerable<string> files,
        IReadOnlyCollection<string> imageExtensions,
        string? preferredFileName,
        IReadOnlySet<string>? iniReferencedPaths = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(imageExtensions);

        IReadOnlyList<string> fileList = files as IReadOnlyList<string> ?? files.ToList();
        if (!string.IsNullOrWhiteSpace(preferredFileName))
        {
            string trimmedPreference = preferredFileName.Trim();
            IReadOnlyList<string> candidates = GetPreviewCandidates(fileList, imageExtensions, iniReferencedPaths);
            foreach (string candidate in candidates)
            {
                if (string.Equals(Path.GetFileName(candidate), trimmedPreference, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }
            }
        }

        return SelectPreviewImage(fileList, imageExtensions, iniReferencedPaths);
    }

    /// <summary>
    /// Steps forward or backward across <paramref name="candidates"/> with wrap-around.
    /// Returns <see langword="null"/> when fewer than two candidates exist or <paramref name="delta"/> is zero.
    /// </summary>
    public static string? StepPreviewCandidate(
        IReadOnlyList<string> candidates,
        string? currentPath,
        int delta)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (candidates.Count < 2 || delta == 0)
        {
            return null;
        }

        int currentIndex = -1;
        if (!string.IsNullOrWhiteSpace(currentPath))
        {
            for (int index = 0; index < candidates.Count; index++)
            {
                if (string.Equals(candidates[index], currentPath, StringComparison.OrdinalIgnoreCase))
                {
                    currentIndex = index;
                    break;
                }
            }
        }

        int baseIndex = currentIndex >= 0 ? currentIndex : 0;
        int nextIndex = ((baseIndex + delta) % candidates.Count + candidates.Count) % candidates.Count;
        return candidates[nextIndex];
    }

    /// <summary>
    /// Picks the best showcase preview image from <paramref name="files"/>, excluding files referenced
    /// by Mod .ini resources or matching standard 3DMigoto texture-map names.
    /// </summary>
    public static string? SelectPreviewImage(
        IEnumerable<string> files,
        IReadOnlyCollection<string> imageExtensions,
        IReadOnlySet<string>? iniReferencedPaths = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(imageExtensions);

        var extensions = new HashSet<string>(imageExtensions, StringComparer.OrdinalIgnoreCase);
        if (extensions.Count == 0)
        {
            return null;
        }

        string? bestPath = null;
        int bestPriority = int.MaxValue;

        foreach (string file in files)
        {
            if (!TryGetPreviewCandidateStem(file, extensions, iniReferencedPaths, out string stem))
            {
                continue;
            }

            int priority = GetPreviewPriority(stem);
            if (bestPath is null
                || priority < bestPriority
                || (priority == bestPriority && StringComparer.CurrentCultureIgnoreCase.Compare(file, bestPath) < 0))
            {
                bestPath = file;
                bestPriority = priority;
            }
        }

        return bestPath;
    }

    private static bool TryGetPreviewCandidateStem(
        string file,
        HashSet<string> extensions,
        IReadOnlySet<string>? iniReferencedPaths,
        out string stem)
    {
        stem = string.Empty;
        if (string.IsNullOrWhiteSpace(file))
        {
            return false;
        }

        string extension = Path.GetExtension(file);
        if (string.IsNullOrEmpty(extension) || !extensions.Contains(extension))
        {
            return false;
        }

        if (IsIniReferenced(file, iniReferencedPaths))
        {
            return false;
        }

        string fileName = Path.GetFileName(file);
        string candidateStem = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(candidateStem))
        {
            return false;
        }

        bool isPreviewNamed = IsOnlineGeneratedPreviewStem(candidateStem)
            || ExactPreviewStems.Contains(candidateStem)
            || HasPreviewKeyword(candidateStem);

        if (!isPreviewNamed && IsLikelyTextureAsset(fileName))
        {
            return false;
        }

        stem = candidateStem;
        return true;
    }

    /// <summary>
    /// Inspects <paramref name="modFolder"/> on disk, excluding any image referenced by .ini files
    /// inside the folder so texture maps never prevent downloading an online showcase preview.
    /// </summary>
    public static string? FindExistingPreview(string modFolder, IReadOnlyCollection<string> imageExtensions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modFolder);
        ArgumentNullException.ThrowIfNull(imageExtensions);

        if (!Directory.Exists(modFolder))
        {
            return null;
        }

        string[] directFiles = Directory.GetFiles(modFolder);
        if (directFiles.Length == 0)
        {
            return null;
        }

        HashSet<string> iniReferenced = CollectIniReferencedImagePaths(modFolder, imageExtensions);
        return SelectPreviewImage(directFiles, imageExtensions, iniReferenced);
    }

    /// <summary>
    /// Chooses a destination preview path in <paramref name="modFolder"/> without overwriting any
    /// existing file (for example an .ini-referenced texture asset that happens to be named preview.png).
    /// </summary>
    public static string ChoosePreviewFilePath(string modFolder, string extension)
        => ChoosePreviewFilePath(modFolder, extension, slotIndex: 1);

    /// <summary>
    /// Chooses a destination path for a manually imported cover image that does not collide with
    /// any file referenced by the Mod's .ini resources.
    /// </summary>
    public static string ChooseImportPreviewFilePath(
        string modFolder,
        string extension,
        IReadOnlySet<string>? iniReferencedPaths = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);

        string normalizedExtension = extension.StartsWith('.') ? extension : "." + extension;
        string primary = Path.Combine(modFolder, "preview" + normalizedExtension);
        if (!IsIniReferenced(primary, iniReferencedPaths) && !Directory.Exists(primary))
        {
            return primary;
        }

        for (int index = 2; ; index++)
        {
            string candidate = Path.Combine(modFolder, $"preview-{index}{normalizedExtension}");
            if (!IsIniReferenced(candidate, iniReferencedPaths) && !File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
        }
    }

    public static bool IsIniReferencedPath(string filePath, IReadOnlySet<string>? iniReferencedPaths)
        => IsIniReferenced(filePath, iniReferencedPaths);

    /// <summary>
    /// Chooses a destination preview path for 1-based <paramref name="slotIndex"/> in <paramref name="modFolder"/>
    /// without overwriting any existing file (<c>preview.ext</c> for slot 1, <c>preview-2.ext</c> for slot 2, etc.).
    /// </summary>
    public static string ChoosePreviewFilePath(string modFolder, string extension, int slotIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);

        string normalizedExtension = extension.StartsWith('.') ? extension : "." + extension;
        if (slotIndex <= 1)
        {
            string primary = Path.Combine(modFolder, "preview" + normalizedExtension);
            if (!File.Exists(primary) && !Directory.Exists(primary))
            {
                return primary;
            }

            string onlineFallback = Path.Combine(modFolder, "preview-online" + normalizedExtension);
            if (!File.Exists(onlineFallback) && !Directory.Exists(onlineFallback))
            {
                return onlineFallback;
            }

            for (int index = 2; ; index++)
            {
                string candidate = Path.Combine(modFolder, $"preview-online-{index}{normalizedExtension}");
                if (!File.Exists(candidate) && !Directory.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        for (int index = slotIndex; ; index++)
        {
            string candidate = Path.Combine(modFolder, $"preview-{index}{normalizedExtension}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>
    /// Returns true when <paramref name="fileName"/> looks like a 3DMigoto/PBR texture map
    /// (such as YaeBodyDiffuse.png, DressOutline.png, BodyLightMap.png, or AyakaBodyShadowRamp.jpg).
    /// </summary>
    public static bool IsLikelyTextureAsset(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        string stem = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(stem))
        {
            return false;
        }

        return TextureMapTokens.Any(token => ContainsAsciiToken(stem, token));
    }

    /// <summary>
    /// Collects full paths of image files referenced by <c>filename = ...</c> entries in Mod .ini files
    /// under <paramref name="modFolder"/> (skipping reparse points and bounded for UI/background safety).
    /// </summary>
    public static HashSet<string> CollectIniReferencedImagePaths(
        string modFolder,
        IReadOnlyCollection<string> imageExtensions)
    {
        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var extensions = new HashSet<string>(imageExtensions, StringComparer.OrdinalIgnoreCase);
        if (extensions.Count == 0 || !Directory.Exists(modFolder))
        {
            return referenced;
        }

        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(modFolder));
        int scannedIniFiles = 0;

        while (pending.Count > 0 && scannedIniFiles < MaximumIniFiles)
        {
            string directory = pending.Pop();
            IEnumerable<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(directory).EnumerateFileSystemInfos();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (FileSystemInfo entry in entries)
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                if ((entry.Attributes & FileAttributes.Directory) != 0)
                {
                    pending.Push(entry.FullName);
                    continue;
                }

                if (!entry.Extension.Equals(".ini", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (++scannedIniFiles > MaximumIniFiles)
                {
                    break;
                }

                CollectReferencesFromIniFile(entry.FullName, extensions, referenced);
            }
        }

        return referenced;
    }

    private static void CollectReferencesFromIniFile(
        string iniPath,
        HashSet<string> imageExtensions,
        HashSet<string> referenced)
    {
        try
        {
            var info = new FileInfo(iniPath);
            if (!info.Exists || info.Length == 0 || info.Length > MaximumIniFileBytes)
            {
                return;
            }

            string iniDirectory = Path.GetDirectoryName(iniPath) ?? string.Empty;
            foreach (string rawLine in File.ReadLines(iniPath, Encoding.UTF8))
            {
                ReadOnlySpan<char> line = rawLine.AsSpan().Trim();
                if (line.IsEmpty || line[0] == ';' || line[0] == '[')
                {
                    continue;
                }

                int equalsIndex = line.IndexOf('=');
                if (equalsIndex <= 0)
                {
                    continue;
                }

                ReadOnlySpan<char> key = line[..equalsIndex].Trim();
                if (!key.Equals("filename", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string rawValue = line[(equalsIndex + 1)..].Trim().ToString();
                if (string.IsNullOrWhiteSpace(rawValue))
                {
                    continue;
                }

                AddCandidateReference(iniDirectory, rawValue, imageExtensions, referenced);
                int commentIndex = rawValue.IndexOf(';');
                if (commentIndex > 0)
                {
                    AddCandidateReference(iniDirectory, rawValue[..commentIndex].Trim(), imageExtensions, referenced);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort INI scan: skip unreadable files rather than failing preview detection.
        }
    }

    private static void AddCandidateReference(
        string iniDirectory,
        string candidate,
        HashSet<string> imageExtensions,
        HashSet<string> referenced)
    {
        string unquoted = candidate.Trim().Trim('"', '\'').Trim();
        if (string.IsNullOrWhiteSpace(unquoted))
        {
            return;
        }

        string normalized = unquoted.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        try
        {
            string extension = Path.GetExtension(normalized);
            if (string.IsNullOrEmpty(extension) || !imageExtensions.Contains(extension))
            {
                return;
            }

            string fullPath = Path.GetFullPath(Path.Combine(iniDirectory, normalized));
            referenced.Add(fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // Ignore malformed paths in INI lines.
        }
    }

    private static bool IsIniReferenced(string file, IReadOnlySet<string>? iniReferencedPaths)
    {
        if (iniReferencedPaths is null || iniReferencedPaths.Count == 0)
        {
            return false;
        }

        if (iniReferencedPaths.Contains(file))
        {
            return true;
        }

        try
        {
            return iniReferencedPaths.Contains(Path.GetFullPath(file));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static int GetPreviewPriority(string stem)
    {
        if (IsOnlineGeneratedPreviewStem(stem))
        {
            return 0;
        }

        if (ExactPreviewStems.Contains(stem))
        {
            return 1;
        }

        if (HasPreviewKeyword(stem))
        {
            return 2;
        }

        return 3;
    }

    private static (string Prefix, int TrailingNumber) SplitTrailingNumber(string stem)
    {
        int end = stem.Length;
        int digitStart = end;
        while (digitStart > 0 && char.IsAsciiDigit(stem[digitStart - 1]))
        {
            digitStart--;
        }

        if (digitStart < end && int.TryParse(stem.AsSpan(digitStart, end - digitStart), out int number))
        {
            return (stem[..digitStart], number);
        }

        return (stem, 0);
    }

    private static bool IsOnlineGeneratedPreviewStem(string stem)
        => stem.Equals("preview-online", StringComparison.OrdinalIgnoreCase)
            || stem.StartsWith("preview-online-", StringComparison.OrdinalIgnoreCase);

    private static bool HasPreviewKeyword(string stem)
        => PreviewTokens.Any(token => ContainsAsciiToken(stem, token))
            || ChinesePreviewKeywords.Any(keyword => stem.Contains(keyword, StringComparison.Ordinal));

    private static bool ContainsAsciiToken(string text, string token)
    {
        int searchStart = 0;
        while (searchStart <= text.Length - token.Length)
        {
            int index = text.IndexOf(token, searchStart, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return false;
            }

            bool startsAtBoundary = index == 0
                || !char.IsAsciiLetter(text[index - 1])
                || (char.IsAsciiLetterUpper(text[index])
                    && (char.IsAsciiLetterLower(text[index - 1])
                        || (index + 1 < text.Length && char.IsAsciiLetterLower(text[index + 1]))));
            int end = index + token.Length;
            bool endsAtBoundary = end == text.Length || !char.IsAsciiLetterLower(text[end]);

            if (startsAtBoundary && endsAtBoundary)
            {
                return true;
            }

            searchStart = index + 1;
        }

        return false;
    }
}

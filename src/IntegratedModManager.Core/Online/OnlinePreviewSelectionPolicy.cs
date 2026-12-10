namespace IntegratedModManager.Core.Online;

public sealed class OnlinePreviewCandidate
{
    public string Url { get; set; } = string.Empty;

    public int PixelWidth { get; set; }

    public int PixelHeight { get; set; }

    public long FileSizeBytes { get; set; }

    public bool IsFallbackThumbnail { get; set; }

    public int SourceOrder { get; set; }
}

public static class OnlinePreviewSelectionPolicy
{
    public static OnlinePreviewCandidate? SelectBest(IEnumerable<OnlinePreviewCandidate>? candidates)
    {
        return candidates?
            .Where(IsUsable)
            .OrderByDescending(IsClearEnough)
            .ThenBy(candidate => candidate.IsFallbackThumbnail)
            .ThenByDescending(GetResolutionTier)
            .ThenBy(candidate => IsClearEnough(candidate) ? candidate.SourceOrder : 0)
            .ThenByDescending(candidate => Math.Min(candidate.PixelWidth, candidate.PixelHeight))
            .ThenByDescending(GetPixelCount)
            .ThenBy(candidate => candidate.SourceOrder)
            .FirstOrDefault();
    }

    public static IReadOnlyList<OnlinePreviewCandidate> SelectOrderedForSave(
        IEnumerable<OnlinePreviewCandidate>? candidates,
        int maxCount = 8)
    {
        if (candidates is null || maxCount <= 0)
        {
            return [];
        }

        List<OnlinePreviewCandidate> usable = candidates
            .Where(IsUsable)
            .OrderBy(candidate => candidate.SourceOrder)
            .GroupBy(candidate => GetCanonicalGameBananaAssetKey(candidate.Url), StringComparer.OrdinalIgnoreCase)
            .Select(group => group
                .OrderByDescending(IsClearEnough)
                .ThenBy(candidate => candidate.IsFallbackThumbnail)
                .ThenByDescending(GetResolutionTier)
                .ThenBy(candidate => candidate.SourceOrder)
                .First())
            .OrderBy(candidate => candidate.SourceOrder)
            .ToList();

        if (usable.Count == 0)
        {
            return [];
        }

        List<OnlinePreviewCandidate> clearShowcase = usable
            .Where(candidate => !candidate.IsFallbackThumbnail && IsClearEnough(candidate))
            .Take(maxCount)
            .ToList();
        if (clearShowcase.Count > 0)
        {
            return clearShowcase;
        }

        List<OnlinePreviewCandidate> nonFallback = usable
            .Where(candidate => !candidate.IsFallbackThumbnail)
            .Take(maxCount)
            .ToList();
        if (nonFallback.Count > 0)
        {
            return nonFallback;
        }

        OnlinePreviewCandidate? bestFallback = SelectBest(usable);
        return bestFallback is null ? [] : [bestFallback];
    }

    public static string GetCanonicalGameBananaAssetKey(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        string trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
        {
            return trimmed;
        }

        string path = uri.AbsolutePath;
        int lastSlash = path.LastIndexOf('/');
        string fileName = lastSlash >= 0 ? path[(lastSlash + 1)..] : path;
        if (TryParseGameBananaResizedPrefix(fileName, out _, out int remainderStart))
        {
            string directory = lastSlash >= 0 ? path[..(lastSlash + 1)] : string.Empty;
            return $"{uri.Scheme}://{uri.Authority}{directory}{fileName[remainderStart..]}";
        }

        return trimmed;
    }

    public static bool IsSmallThumbnailUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        string fileName = Path.GetFileName(uri.AbsolutePath);
        return TryParseGameBananaResizedPrefix(fileName, out int width, out _) && width < 720;
    }

    private static bool TryParseGameBananaResizedPrefix(string fileName, out int width, out int remainderStart)
    {
        width = 0;
        remainderStart = 0;
        int underscoreIndex = fileName.IndexOf('_');
        if (underscoreIndex <= 0 || underscoreIndex >= fileName.Length - 1)
        {
            return false;
        }

        ReadOnlySpan<char> prefix = fileName.AsSpan(0, underscoreIndex);
        int dashIndex = prefix.IndexOf('-');
        if (dashIndex <= 0 || dashIndex >= prefix.Length - 1)
        {
            return false;
        }

        if (int.TryParse(prefix[..dashIndex], out int parsedWidth)
            && int.TryParse(prefix[(dashIndex + 1)..], out int quality)
            && parsedWidth > 0
            && quality > 0
            && quality <= 100)
        {
            width = parsedWidth;
            remainderStart = underscoreIndex + 1;
            return true;
        }

        return false;
    }

    public static bool IsClearEnough(OnlinePreviewCandidate candidate)
    {
        if (!IsUsable(candidate))
        {
            return false;
        }

        int shortestEdge = Math.Min(candidate.PixelWidth, candidate.PixelHeight);
        int longestEdge = Math.Max(candidate.PixelWidth, candidate.PixelHeight);
        double aspectRatio = (double)longestEdge / shortestEdge;
        return shortestEdge >= 360
            && longestEdge >= 720
            && GetPixelCount(candidate) >= 300_000
            && aspectRatio <= 3.2d;
    }

    private static int GetResolutionTier(OnlinePreviewCandidate candidate)
    {
        if (!IsClearEnough(candidate))
        {
            return 0;
        }

        int shortestEdge = Math.Min(candidate.PixelWidth, candidate.PixelHeight);
        int longestEdge = Math.Max(candidate.PixelWidth, candidate.PixelHeight);
        return shortestEdge >= 720 && longestEdge >= 1280 ? 2 : 1;
    }

    private static bool IsUsable(OnlinePreviewCandidate candidate)
    {
        return candidate is not null
            && !string.IsNullOrWhiteSpace(candidate.Url)
            && candidate.PixelWidth > 0
            && candidate.PixelHeight > 0
            && candidate.FileSizeBytes > 0;
    }

    private static long GetPixelCount(OnlinePreviewCandidate candidate)
    {
        return (long)candidate.PixelWidth * candidate.PixelHeight;
    }
}

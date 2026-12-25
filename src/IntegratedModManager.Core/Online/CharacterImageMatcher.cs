namespace IntegratedModManager.Core.Online;

public sealed record CharacterScreenRegion(double X, double Y, double Width, double Height)
{
    public bool IsValid => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Width) && double.IsFinite(Height)
        && X >= 0 && Y >= 0 && Width >= .01 && Height >= .01 && X + Width <= 1.00001 && Y + Height <= 1.00001;
}

/// <summary>
/// Small local HUD references, with an unknown state and temporal confirmation. A character may have several references
/// (the same HUD by day and night, or in and out of combat); it scores as its best one.
/// </summary>
public sealed class CharacterImageMatcher
{
    public const int Side = 24;
    public const int FeatureBytes = Side * Side * 3;

    /// <summary>How many references one character keeps; a new one replaces the oldest.</summary>
    public const int MaxReferencesPerCharacter = 6;

    /// <summary>The score a frame needs, and how far ahead of the next character it must be.</summary>
    public const double DefaultThreshold = .85, DefaultMargin = .03;

    /// <summary>Blank frames in a row before <see cref="SeesOnlyBlankFrames"/>.</summary>
    public const int BlankFramesBeforeHint = 5;

    private string? candidate;
    private int streak, blankStreak;
    public void Reset() { candidate = null; streak = 0; blankStreak = 0; Undecided = null; }

    /// <summary>The two characters the last frame matched equally well, so neither counts: their references look alike.</summary>
    public (string First, string Second)? Undecided { get; private set; }

    /// <summary>
    /// The last frames were all black or one flat colour: what a capture of an exclusive full-screen game, or a region
    /// over an empty part of the screen, gives. Worth telling the user, since waiting will not help.
    /// </summary>
    public bool SeesOnlyBlankFrames => blankStreak >= BlankFramesBeforeHint;

    public string? Observe(byte[] frame, IReadOnlyDictionary<string, byte[]> templates,
        out double confidence, double threshold = DefaultThreshold, double margin = DefaultMargin)
        => Observe(frame, templates.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<byte[]>)[pair.Value]), out confidence, threshold, margin);

    public string? Observe(byte[] frame, IReadOnlyDictionary<string, IReadOnlyList<byte[]>> references,
        out double confidence, double threshold = DefaultThreshold, double margin = DefaultMargin)
    {
        confidence = 0;
        if (frame.Length != FeatureBytes || !HasDetail(frame))
        {
            int blanks = blankStreak + 1;
            Reset();
            blankStreak = blanks;
            return null;
        }
        blankStreak = 0;
        var matches = references
            .Select(pair => (pair.Key, Usable: pair.Value.Where(reference => reference.Length == FeatureBytes && HasDetail(reference)).ToArray()))
            .Where(pair => pair.Usable.Length > 0)
            .Select(pair => (pair.Key, Score: pair.Usable.Max(reference => Similarity(frame, reference))))
            .OrderByDescending(pair => pair.Score).ToArray();
        if (matches.Length == 0) { Reset(); return null; }
        confidence = matches[0].Score;
        if (confidence < threshold || (matches.Length > 1 && confidence - matches[1].Score < margin))
        {
            Reset();
            if (confidence >= threshold) Undecided = (matches[0].Key, matches[1].Key);
            return null;
        }
        Undecided = null;
        if (candidate == matches[0].Key) streak++; else { candidate = matches[0].Key; streak = 1; }
        return streak >= 3 ? candidate : null;
    }

    /// <summary>The references a character keeps after adding one: the newest last, at most <see cref="MaxReferencesPerCharacter"/>.</summary>
    public static List<byte[]> AddReference(IEnumerable<byte[]>? existing, byte[] reference)
    {
        var references = (existing ?? []).Where(item => item.Length == FeatureBytes).ToList();
        references.Add(reference);
        return references.Skip(Math.Max(0, references.Count - MaxReferencesPerCharacter)).ToList();
    }

    /// <summary>
    /// Takes a picture kept for one character away from all others, which could no longer be told apart from it; returns
    /// whose references changed. A character without any left is removed.
    /// </summary>
    public static string[] RemoveFromOthers(IDictionary<string, List<byte[]>> references, string role, byte[] reference)
    {
        var changed = new List<string>();
        foreach (string other in references.Keys.Where(key => !key.Equals(role, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            List<byte[]> kept = [.. references[other].Where(item => item.Length != FeatureBytes || Similarity(item, reference) <= 1 - DefaultMargin)];
            if (kept.Count == references[other].Count) continue;
            changed.Add(other);
            if (kept.Count > 0) references[other] = kept; else references.Remove(other);
        }
        return [.. changed];
    }

    /// <summary>The region looks as it did: no cell changed by more than a trace. A name in it is still the same one.</summary>
    public static bool IsStill(byte[] before, byte[] now)
    {
        if (before.Length != now.Length) return false;
        for (int at = 0; at < now.Length; at++) if (Math.Abs(before[at] - now[at]) > 3) return false;
        return true;
    }

    public static bool HasDetail(byte[] pixels)
    {
        if (pixels.Length != FeatureBytes) return false;
        var luminance = Enumerable.Range(0, Side * Side)
            .Select(i => (pixels[i * 3] + pixels[i * 3 + 1] + pixels[i * 3 + 2]) / 3d).ToArray();
        double mean = luminance.Average();
        return luminance.Average(x => (x - mean) * (x - mean)) >= 100;
    }

    /// <summary>
    /// The region shrunk to <see cref="Side"/> x <see cref="Side"/> BGR cells, each the average of the pixels it covers:
    /// a fine HUD detail or a single bright pixel no longer decides a cell the way picking one pixel did.
    /// </summary>
    public static byte[] Extract(byte[] bgra, int width, int height, CharacterScreenRegion region)
    {
        if (!region.IsValid || width <= 0 || height <= 0 || (long)width * height * 4 != bgra.LongLength)
            throw new ArgumentException("Invalid image or region.");
        var result = new byte[FeatureBytes];
        for (int y = 0; y < Side; y++)
        {
            (int top, int bottom) = Span(region.Y, region.Height, y, height);
            for (int x = 0; x < Side; x++)
            {
                (int left, int right) = Span(region.X, region.Width, x, width);
                long b = 0, g = 0, r = 0;
                for (int py = top; py < bottom; py++)
                {
                    int row = py * width;
                    for (int px = left; px < right; px++)
                    {
                        int at = (row + px) * 4;
                        b += bgra[at]; g += bgra[at + 1]; r += bgra[at + 2];
                    }
                }
                long count = (long)(bottom - top) * (right - left);
                int cell = (y * Side + x) * 3;
                result[cell] = (byte)((b + count / 2) / count);
                result[cell + 1] = (byte)((g + count / 2) / count);
                result[cell + 2] = (byte)((r + count / 2) / count);
            }
        }
        return result;
    }

    // The pixels one cell covers along one axis: at least one, and inside the image.
    private static (int Start, int End) Span(double offset, double size, int cell, int pixels)
    {
        int start = Math.Clamp((int)Math.Floor((offset + cell * size / Side) * pixels), 0, pixels - 1);
        int end = Math.Clamp((int)Math.Floor((offset + (cell + 1) * size / Side) * pixels), start + 1, pixels);
        return (start, end);
    }

    /// <summary>
    /// 1 for the same picture. Mostly the shape (correlation per colour channel, so a HUD that is a little brighter,
    /// darker or tinted still matches), partly the colours themselves (so two characters drawn alike in different
    /// colours stay apart).
    /// </summary>
    public static double Similarity(byte[] a, byte[] b)
    {
        double correlation = 0;
        for (int channel = 0; channel < 3; channel++) correlation += Correlation(a, b, channel);
        long error = 0;
        for (int i = 0; i < a.Length; i++) error += Math.Abs(a[i] - b[i]);
        double colour = 1 - error / (255d * a.Length);
        return Math.Min(1, .7 * correlation / 3 + .3 * colour);
    }

    private static double Correlation(byte[] a, byte[] b, int channel)
    {
        const int cells = Side * Side;
        double meanA = 0, meanB = 0;
        for (int i = 0; i < cells; i++) { meanA += a[i * 3 + channel]; meanB += b[i * 3 + channel]; }
        meanA /= cells; meanB /= cells;
        double covariance = 0, varianceA = 0, varianceB = 0;
        for (int i = 0; i < cells; i++)
        {
            double da = a[i * 3 + channel] - meanA, db = b[i * 3 + channel] - meanB;
            covariance += da * db; varianceA += da * da; varianceB += db * db;
        }
        // A channel that is flat in both (a grey HUD's colour difference) agrees; flat in only one, it does not.
        const double flat = cells * 4.0;
        if (varianceA < flat && varianceB < flat) return 1;
        if (varianceA < flat || varianceB < flat) return 0;
        return covariance / Math.Sqrt(varianceA * varianceB);
    }
}

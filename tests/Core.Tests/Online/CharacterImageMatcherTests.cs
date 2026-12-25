using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests;

public sealed class CharacterImageMatcherTests
{
    private static byte[] Pattern(bool inverse = false) => Enumerable.Range(0, CharacterImageMatcher.FeatureBytes)
        .Select(i => (byte)(((i / 3 % 2 == 0) ^ inverse) ? 30 : 230)).ToArray();

    [Fact]
    public void SwitchRequiresThreeConsecutiveReliableObservations()
    {
        var matcher = new CharacterImageMatcher();
        var templates = new Dictionary<string, byte[]> { ["A"] = Pattern(), ["B"] = Pattern(true) };
        Assert.Null(matcher.Observe(Pattern(), templates, out _));
        Assert.Null(matcher.Observe(Pattern(), templates, out _));
        Assert.Equal("A", matcher.Observe(Pattern(), templates, out double confidence));
        Assert.Equal(1d, confidence, 6);
        Assert.Null(matcher.Observe(Pattern(true), templates, out _));
        Assert.Null(matcher.Observe(Pattern(true), templates, out _));
        Assert.Equal("B", matcher.Observe(Pattern(true), templates, out _));
    }

    [Fact]
    public void AmbiguousOrBlankFramesResetConfirmation()
    {
        var matcher = new CharacterImageMatcher();
        var templates = new Dictionary<string, byte[]> { ["A"] = Pattern(), ["B"] = Pattern() };
        for (int i = 0; i < 4; i++) Assert.Null(matcher.Observe(Pattern(), templates, out _));
        templates.Remove("B");
        Assert.Null(matcher.Observe(Pattern(), templates, out _));
        Assert.Null(matcher.Observe(new byte[CharacterImageMatcher.FeatureBytes], templates, out _));
        Assert.Null(matcher.Observe(Pattern(), templates, out _));
        Assert.Null(matcher.Observe(Pattern(), templates, out _));
        Assert.Equal("A", matcher.Observe(Pattern(), templates, out _));
    }

    [Fact]
    public void SceneWithNoMatchNeverReturnsACharacter()
    {
        var matcher = new CharacterImageMatcher();
        var templates = new Dictionary<string, byte[]> { ["A"] = Pattern() };
        for (int i = 0; i < 5; i++) Assert.Null(matcher.Observe(Pattern(true), templates, out _));
    }

    [Fact]
    public void OnlyBlankFramesInARowAreReported()
    {
        var matcher = new CharacterImageMatcher();
        var templates = new Dictionary<string, byte[]> { ["A"] = Pattern() };
        var black = new byte[CharacterImageMatcher.FeatureBytes];
        for (int i = 1; i < CharacterImageMatcher.BlankFramesBeforeHint; i++) matcher.Observe(black, templates, out _);
        Assert.False(matcher.SeesOnlyBlankFrames);
        matcher.Observe(black, templates, out _);
        Assert.True(matcher.SeesOnlyBlankFrames);
        // A frame with detail, or a pause (Reset), starts counting again.
        matcher.Observe(Pattern(true), templates, out _);
        Assert.False(matcher.SeesOnlyBlankFrames);
        for (int i = 0; i < CharacterImageMatcher.BlankFramesBeforeHint; i++) matcher.Observe(black, templates, out _);
        matcher.Reset();
        Assert.False(matcher.SeesOnlyBlankFrames);
    }

    [Fact]
    public void FlatColorIsNotAUsableReference()
    {
        byte[] red = Enumerable.Range(0, CharacterImageMatcher.FeatureBytes).Select(i => (byte)(i % 3 == 2 ? 255 : 0)).ToArray();
        Assert.False(CharacterImageMatcher.HasDetail(red));
    }

    [Fact]
    public void RegionExtractionIgnoresPixelsOutsideSelectedHud()
    {
        var image = new byte[48 * 24 * 4];
        byte[] pattern = Pattern();
        for (int y = 0; y < 24; y++) for (int x = 0; x < 24; x++) for (int c = 0; c < 3; c++)
            image[(y * 48 + x + 24) * 4 + c] = pattern[(y * 24 + x) * 3 + c];
        Assert.Equal(pattern, CharacterImageMatcher.Extract(image, 48, 24, new(.5, 0, .5, 1)));
    }

    [Theory]
    [InlineData(-.1, 0, .5, .5)]
    [InlineData(0, 0, 0, .5)]
    [InlineData(.8, 0, .5, .5)]
    [InlineData(0, double.NaN, .5, .5)]
    public void InvalidCropIsRejected(double x, double y, double w, double h)
    {
        var crop = new CharacterScreenRegion(x, y, w, h);
        Assert.False(crop.IsValid);
        Assert.Throws<ArgumentException>(() => CharacterImageMatcher.Extract(new byte[24 * 24 * 4], 24, 24, crop));
    }
    // A HUD-like picture: a few shapes over a gradient, different for each seed.
    private static byte[] Portrait(int seed)
    {
        var random = new Random(seed);
        var pixels = new byte[CharacterImageMatcher.FeatureBytes];
        int cx = random.Next(6, 18), cy = random.Next(6, 18), radius = random.Next(4, 9);
        byte[] colour = [(byte)random.Next(40, 250), (byte)random.Next(40, 250), (byte)random.Next(40, 250)];
        for (int y = 0; y < CharacterImageMatcher.Side; y++)
            for (int x = 0; x < CharacterImageMatcher.Side; x++)
            {
                bool inside = (x - cx) * (x - cx) + (y - cy) * (y - cy) <= radius * radius;
                bool bar = (x + seed) % 7 == 0;
                for (int c = 0; c < 3; c++)
                    pixels[(y * CharacterImageMatcher.Side + x) * 3 + c] = inside ? colour[c] : bar ? (byte)200 : (byte)(20 + y * 3 + c * 10);
            }
        return pixels;
    }

    // The same picture as the game might show it: brighter or darker, with a little noise.
    private static byte[] Shifted(byte[] picture, double gain, int offset, int noise, int seed = 7)
    {
        var random = new Random(seed);
        return picture.Select(value => (byte)Math.Clamp(value * gain + offset + random.Next(-noise, noise + 1), 0, 255)).ToArray();
    }

    [Theory]
    [InlineData(1.0, 25, 6)]   // brighter, slightly noisy
    [InlineData(0.8, 0, 6)]    // darker
    [InlineData(1.1, -15, 10)] // more contrast, noisier
    public void ACharacterIsRecognisedWhenTheHudIsBrighterDarkerOrNoisy(double gain, int offset, int noise)
    {
        var matcher = new CharacterImageMatcher();
        var references = new Dictionary<string, IReadOnlyList<byte[]>> { ["A"] = [Portrait(1)], ["B"] = [Portrait(2)], ["C"] = [Portrait(3)] };
        byte[] frame = Shifted(Portrait(2), gain, offset, noise);
        string? seen = null;
        for (int i = 0; i < 3; i++) seen = matcher.Observe(frame, references, out _);
        Assert.Equal("B", seen);
    }

    [Fact]
    public void AnUnknownCharacterIsNotTakenForAKnownOne()
    {
        var matcher = new CharacterImageMatcher();
        var references = new Dictionary<string, IReadOnlyList<byte[]>> { ["A"] = [Portrait(1)], ["B"] = [Portrait(2)] };
        for (int seed = 10; seed < 30; seed++)
        {
            matcher.Reset();
            for (int i = 0; i < 3; i++) Assert.Null(matcher.Observe(Portrait(seed), references, out _));
        }
    }

    [Fact]
    public void ACharacterScoresAsItsBestReference()
    {
        var matcher = new CharacterImageMatcher();
        byte[] night = Shifted(Portrait(4), .45, 0, 0);
        var references = new Dictionary<string, IReadOnlyList<byte[]>> { ["A"] = [Portrait(4), night], ["B"] = [Portrait(5)] };
        string? seen = null;
        double confidence = 0;
        for (int i = 0; i < 3; i++) seen = matcher.Observe(night, references, out confidence);
        Assert.Equal("A", seen);
        Assert.Equal(1d, confidence, 6);
    }

    [Fact]
    public void AddingAReferenceKeepsTheNewestSix()
    {
        List<byte[]> references = [];
        for (int i = 0; i < 8; i++) references = CharacterImageMatcher.AddReference(references, Portrait(i));
        Assert.Equal(CharacterImageMatcher.MaxReferencesPerCharacter, references.Count);
        Assert.Equal(Portrait(2), references[0]);
        Assert.Equal(Portrait(7), references[^1]);
        // Damaged entries from an older file are dropped.
        Assert.Single(CharacterImageMatcher.AddReference([new byte[5]], Portrait(1)));
    }

    [Fact]
    public void ExtractionAveragesThePixelsEachCellCovers()
    {
        // A 48 x 48 checkerboard of black and white pixels: every cell covers two of each, so it is mid grey.
        var image = new byte[48 * 48 * 4];
        for (int y = 0; y < 48; y++) for (int x = 0; x < 48; x++) for (int c = 0; c < 3; c++)
            image[(y * 48 + x) * 4 + c] = (byte)((x + y) % 2 == 0 ? 0 : 255);
        byte[] feature = CharacterImageMatcher.Extract(image, 48, 48, new(0, 0, 1, 1));
        Assert.All(feature, value => Assert.InRange(value, 127, 128));
    }

    private static byte[] Halves(Func<int, int, bool> white)
    {
        var cells = new byte[CharacterImageMatcher.FeatureBytes];
        for (int i = 0; i < cells.Length; i++) cells[i] = white(i / 3 % CharacterImageMatcher.Side, i / 3 / CharacterImageMatcher.Side) ? (byte)255 : (byte)0;
        return cells;
    }

    // Seen in a real profile: the same picture had been saved for two characters, and neither was ever recognised.
    [Fact]
    public void TheSamePictureForTwoCharacters_IsNamed_AndGoesToTheOneItIsSavedForLast()
    {
        byte[] left = Halves((x, _) => x < 12), top = Halves((_, y) => y < 12);
        var references = new Dictionary<string, List<byte[]>>(StringComparer.OrdinalIgnoreCase) { ["A"] = [top, left], ["B"] = [left], ["C"] = [left] };
        IReadOnlyDictionary<string, IReadOnlyList<byte[]>> Now() => references.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<byte[]>)pair.Value);
        var matcher = new CharacterImageMatcher();
        for (int i = 0; i < 4; i++) Assert.Null(matcher.Observe(left, Now(), out _));
        Assert.NotNull(matcher.Undecided);

        Assert.Equal(["A", "C"], CharacterImageMatcher.RemoveFromOthers(references, "b", left).Order());
        Assert.Same(top, Assert.Single(references["A"]));
        Assert.False(references.ContainsKey("C"));
        string? seen = null;
        for (int i = 0; i < 3; i++) seen = matcher.Observe(left, Now(), out _);
        Assert.Equal("B", seen);
        Assert.Null(matcher.Undecided);
    }

    [Fact]
    public void AStillPicture_IsNotReadAgain_AndAChangedCellIs()
    {
        byte[] before = [.. Enumerable.Range(0, CharacterImageMatcher.FeatureBytes).Select(at => (byte)(at % 200))], now = [.. before];
        now[5] += 3;
        Assert.True(CharacterImageMatcher.IsStill(before, now));
        now[5]++;
        Assert.False(CharacterImageMatcher.IsStill(before, now));
        Assert.False(CharacterImageMatcher.IsStill(before, now[1..]));
    }
}

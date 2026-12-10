using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests;

public sealed class OnlinePreviewSelectionPolicyTests
{
    [Fact]
    public void SelectBest_PrefersClearScreenshotOverListThumbnail()
    {
        OnlinePreviewCandidate thumbnail = Candidate("thumbnail", 530, 298, fallback: true, order: 0);
        OnlinePreviewCandidate screenshot = Candidate("screenshot", 1280, 720, fallback: false, order: 1);

        OnlinePreviewCandidate? selected = OnlinePreviewSelectionPolicy.SelectBest([thumbnail, screenshot]);

        Assert.Same(screenshot, selected);
    }

    [Fact]
    public void SelectBest_UsesHighestUsefulResolutionAmongScreenshots()
    {
        OnlinePreviewCandidate smaller = Candidate("smaller", 800, 450, fallback: false, order: 0);
        OnlinePreviewCandidate larger = Candidate("larger", 1920, 1080, fallback: false, order: 1);

        OnlinePreviewCandidate? selected = OnlinePreviewSelectionPolicy.SelectBest([smaller, larger]);

        Assert.Same(larger, selected);
    }

    [Fact]
    public void SelectBest_PrefersClearImageOverExtremeBanner()
    {
        OnlinePreviewCandidate banner = Candidate("banner", 2400, 300, fallback: false, order: 0);
        OnlinePreviewCandidate screenshot = Candidate("screenshot", 800, 450, fallback: false, order: 1);

        OnlinePreviewCandidate? selected = OnlinePreviewSelectionPolicy.SelectBest([banner, screenshot]);

        Assert.Same(screenshot, selected);
    }

    [Fact]
    public void SelectBest_FallsBackToValidThumbnailWhenNoScreenshotLoads()
    {
        OnlinePreviewCandidate thumbnail = Candidate("thumbnail", 530, 298, fallback: true, order: 0);

        OnlinePreviewCandidate? selected = OnlinePreviewSelectionPolicy.SelectBest([thumbnail]);

        Assert.Same(thumbnail, selected);
    }

    [Fact]
    public void SelectBest_IgnoresCandidatesWithoutDecodedDimensions()
    {
        OnlinePreviewCandidate invalid = Candidate("invalid", 0, 0, fallback: false, order: 0);
        OnlinePreviewCandidate valid = Candidate("valid", 800, 450, fallback: false, order: 1);

        OnlinePreviewCandidate? selected = OnlinePreviewSelectionPolicy.SelectBest([invalid, valid]);

        Assert.Same(valid, selected);
    }

    [Fact]
    public void SelectBest_PrefersAuthorCoverOrderWithinSameResolutionTier()
    {
        OnlinePreviewCandidate frontCover = new()
        {
            Url = "front",
            PixelWidth = 800,
            PixelHeight = 450,
            FileSizeBytes = 90_000,
            IsFallbackThumbnail = false,
            SourceOrder = 0
        };
        OnlinePreviewCandidate backViewLargerCrop = new()
        {
            Url = "back",
            PixelWidth = 800,
            PixelHeight = 600,
            FileSizeBytes = 250_000,
            IsFallbackThumbnail = false,
            SourceOrder = 1
        };

        OnlinePreviewCandidate? selected = OnlinePreviewSelectionPolicy.SelectBest([frontCover, backViewLargerCrop]);

        Assert.Same(frontCover, selected);

        OnlinePreviewCandidate hdFront = new()
        {
            Url = "hd-front",
            PixelWidth = 1920,
            PixelHeight = 1080,
            FileSizeBytes = 300_000,
            IsFallbackThumbnail = false,
            SourceOrder = 0
        };
        OnlinePreviewCandidate hdBack = new()
        {
            Url = "hd-back",
            PixelWidth = 1920,
            PixelHeight = 1080,
            FileSizeBytes = 600_000,
            IsFallbackThumbnail = false,
            SourceOrder = 1
        };

        Assert.Same(hdFront, OnlinePreviewSelectionPolicy.SelectBest([hdFront, hdBack]));
    }

    [Fact]
    public void SelectBest_PrefersLargerThumbnailWhenNoCandidateIsClearEnough()
    {
        OnlinePreviewCandidate tiny = Candidate("tiny", 220, 124, fallback: true, order: 0);
        OnlinePreviewCandidate medium = Candidate("medium", 530, 298, fallback: true, order: 1);

        OnlinePreviewCandidate? selected = OnlinePreviewSelectionPolicy.SelectBest([tiny, medium]);

        Assert.Same(medium, selected);
    }

    [Theory]
    [InlineData("https://images.gamebanana.com/img/ss/mods/220-90_683f2376a48da.jpg", true)]
    [InlineData("https://images.gamebanana.com/img/ss/mods/530-90_683f2376a48da.jpg", true)]
    [InlineData("https://images.gamebanana.com/img/ss/mods/800-90_683f2376a48da.jpg", false)]
    [InlineData("https://images.gamebanana.com/img/ss/mods/680adb82bcb96.jpg", false)]
    [InlineData("https://images.gamebanana.com/img/ss/mods/not-a-num_abc.jpg", false)]
    [InlineData("https://images.gamebanana.com/img/ss/mods/220-0_abc.jpg", false)]
    [InlineData("not-a-url", false)]
    [InlineData("", false)]
    public void IsSmallThumbnailUrlDetectsGameBananaSmallThumbnailsOnly(string url, bool expected)
        => Assert.Equal(expected, OnlinePreviewSelectionPolicy.IsSmallThumbnailUrl(url));

    [Fact]
    public void GetCanonicalGameBananaAssetKeyNormalizesResizedVariants()
    {
        string full = "https://images.gamebanana.com/img/ss/mods/683f2376a48da.jpg";
        string resized800 = "https://images.gamebanana.com/img/ss/mods/800-90_683f2376a48da.jpg";
        string resized220 = "https://images.gamebanana.com/img/ss/mods/220-90_683f2376a48da.jpg";

        Assert.Equal(full, OnlinePreviewSelectionPolicy.GetCanonicalGameBananaAssetKey(full));
        Assert.Equal(full, OnlinePreviewSelectionPolicy.GetCanonicalGameBananaAssetKey(resized800));
        Assert.Equal(full, OnlinePreviewSelectionPolicy.GetCanonicalGameBananaAssetKey(resized220));
        Assert.Equal(string.Empty, OnlinePreviewSelectionPolicy.GetCanonicalGameBananaAssetKey(" "));
        Assert.Equal("not-a-url", OnlinePreviewSelectionPolicy.GetCanonicalGameBananaAssetKey("not-a-url"));
    }

    [Fact]
    public void SelectOrderedForSaveKeepsClearShowcaseImagesInAuthorOrderAndDeduplicatesVariants()
    {
        OnlinePreviewCandidate fullCover = Candidate("https://images.gamebanana.com/img/ss/mods/a1.jpg", 1920, 1080, fallback: false, order: 0);
        OnlinePreviewCandidate resizedCover = Candidate("https://images.gamebanana.com/img/ss/mods/800-90_a1.jpg", 800, 450, fallback: false, order: 1);
        OnlinePreviewCandidate banner = Candidate("https://images.gamebanana.com/img/ss/mods/banner.jpg", 2400, 300, fallback: false, order: 2);
        OnlinePreviewCandidate secondShot = Candidate("https://images.gamebanana.com/img/ss/mods/800-90_a2.jpg", 800, 600, fallback: false, order: 3);
        OnlinePreviewCandidate thirdShot = Candidate("https://images.gamebanana.com/img/ss/mods/800-90_a3.jpg", 800, 450, fallback: false, order: 4);
        OnlinePreviewCandidate fallbackThumb = Candidate("https://images.gamebanana.com/img/ss/mods/220-90_thumb.jpg", 220, 124, fallback: true, order: 5);

        IReadOnlyList<OnlinePreviewCandidate> selected = OnlinePreviewSelectionPolicy.SelectOrderedForSave(
            [fullCover, resizedCover, banner, secondShot, thirdShot, fallbackThumb],
            maxCount: 2);

        Assert.Equal([fullCover, secondShot], selected);

        // Falls back to non-clear showcase or best fallback thumbnail when no clear showcase exists.
        OnlinePreviewCandidate smallNonFallback = Candidate("https://images.gamebanana.com/img/ss/mods/small.jpg", 500, 300, fallback: false, order: 0);
        Assert.Equal([smallNonFallback], OnlinePreviewSelectionPolicy.SelectOrderedForSave([smallNonFallback, fallbackThumb]));
        Assert.Equal([fallbackThumb], OnlinePreviewSelectionPolicy.SelectOrderedForSave([fallbackThumb]));
        Assert.Empty(OnlinePreviewSelectionPolicy.SelectOrderedForSave(null));
        Assert.Empty(OnlinePreviewSelectionPolicy.SelectOrderedForSave([fullCover], maxCount: 0));
    }

    private static OnlinePreviewCandidate Candidate(
        string url,
        int width,
        int height,
        bool fallback,
        int order)
    {
        return new OnlinePreviewCandidate
        {
            Url = url,
            PixelWidth = width,
            PixelHeight = height,
            FileSizeBytes = Math.Max(1, width * height / 5),
            IsFallbackThumbnail = fallback,
            SourceOrder = order
        };
    }
}

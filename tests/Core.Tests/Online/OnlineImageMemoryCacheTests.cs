using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests;

public sealed class OnlineImageMemoryCacheTests
{
    [Fact]
    public void ConstructorRejectsNonPositiveCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineImageMemoryCache<string>(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineImageMemoryCache<string>(-5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineImageMemoryCache<string>(4, 0));
    }

    [Fact]
    public void ByteBudgetEvictsOldestEntriesAndSkipsOversizedItems()
    {
        var cache = new OnlineImageMemoryCache<string>(capacity: 10, maxBytes: 100);
        cache.Set("a", "img-a", 40);
        cache.Set("b", "img-b", 40);
        Assert.Equal(80, cache.TotalBytes);

        // Adding "c" (40 bytes) exceeds 100 bytes, so oldest "a" is evicted.
        cache.Set("c", "img-c", 40);
        Assert.Equal(80, cache.TotalBytes);
        Assert.False(cache.TryGet("a", out _));
        Assert.True(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out _));

        // Overwriting "b" with a larger value updates byte accounting and evicts "c" when needed.
        cache.Set("b", "img-b-tall", 70);
        Assert.Equal(70, cache.TotalBytes);
        Assert.True(cache.TryGet("b", out string? tallB));
        Assert.Equal("img-b-tall", tallB);
        Assert.False(cache.TryGet("c", out _));

        // An individual entry exceeding maxBytes is skipped and removes any previous entry for that key.
        cache.Set("b", "img-b-huge", 150);
        Assert.Equal(0, cache.TotalBytes);
        Assert.Equal(0, cache.Count);
        Assert.False(cache.TryGet("b", out _));

        cache.Set("huge-new", "img-huge", 120);
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.TotalBytes);
    }

    [Fact]
    public void EvictsLeastRecentlyUsedAndPromotesReads()
    {
        var cache = new OnlineImageMemoryCache<string>(capacity: 2);
        cache.Set("a", "img-a");
        cache.Set("b", "img-b");

        Assert.True(cache.TryGet("a", out string? hitA));
        Assert.Equal("img-a", hitA);

        // Accessing "a" promoted it, so "b" is evicted next.
        cache.Set("c", "img-c");
        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGet("a", out _));
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out string? hitC));
        Assert.Equal("img-c", hitC);
    }

    [Fact]
    public void KeysPreserveCaseToMatchDiskCacheUrlHashing()
    {
        var cache = new OnlineImageMemoryCache<string>(capacity: 4);
        cache.Set("640|https://example.test/Img.jpg", "upper");
        cache.Set("640|https://example.test/img.jpg", "lower");

        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGet("640|https://example.test/Img.jpg", out string? upper));
        Assert.True(cache.TryGet("640|https://example.test/img.jpg", out string? lower));
        Assert.Equal("upper", upper);
        Assert.Equal("lower", lower);
    }

    [Fact]
    public void OverwritingExistingKeyUpdatesValueAndPromotesIt()
    {
        var cache = new OnlineImageMemoryCache<string>(capacity: 2);
        cache.Set("a", "v1");
        cache.Set("b", "v2");
        cache.Set("a", "v1-new");
        cache.Set("c", "v3");

        Assert.True(cache.TryGet("a", out string? hitA));
        Assert.Equal("v1-new", hitA);
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out _));
    }

    [Fact]
    public void RemoveClearAndBlankKeysBehaveSafely()
    {
        var cache = new OnlineImageMemoryCache<string>(capacity: 4);
        Assert.False(cache.TryGet(null, out _));
        Assert.False(cache.TryGet("  ", out _));
        Assert.False(cache.Remove(null));
        Assert.False(cache.Remove("missing"));

        cache.Set("k1", "v1");
        cache.Set("k2", "v2");
        Assert.False(cache.Remove("K1"));
        Assert.True(cache.Remove("k1"));
        Assert.Equal(1, cache.Count);
        Assert.False(cache.TryGet("k1", out _));

        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.False(cache.TryGet("k2", out _));
    }
}

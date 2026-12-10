using System.Net;
using System.Net.Http.Headers;
using System.Text;
using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests;

public sealed class GameBananaUpdateCheckerTests
{
    [Fact]
    public void BatchUrlRequestsItemsInOrderWithMinimalUpdateFields()
    {
        string url = GameBananaUpdateChecker.BatchUrl([101, 202]);
        Assert.StartsWith("https://api.gamebanana.com/Core/Item/Data?", url);
        Assert.True(url.IndexOf("itemid%5B%5D=101", StringComparison.Ordinal) < url.IndexOf("itemid%5B%5D=202", StringComparison.Ordinal));
        Assert.Contains("mdate", url, StringComparison.Ordinal);
        Assert.DoesNotContain("Files().aFiles()", url, StringComparison.Ordinal);
        Assert.EndsWith("return_keys=true&format=json_min", url);
    }

    [Fact]
    public void BatchUrlRejectsEmptyOversizedOrInvalidRequests()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GameBananaUpdateChecker.BatchUrl([]));
        Assert.Throws<ArgumentOutOfRangeException>(() => GameBananaUpdateChecker.BatchUrl(Enumerable.Range(1, GameBananaUpdateChecker.MaxBatch + 1).ToArray()));
        Assert.Throws<ArgumentOutOfRangeException>(() => GameBananaUpdateChecker.BatchUrl([10, 0]));
        Assert.Equal(
            GameBananaUpdateChecker.MaxBatch,
            GameBananaUpdateChecker.BatchUrl(Enumerable.Range(1, GameBananaUpdateChecker.MaxBatch).ToArray()).Split("itemid%5B%5D=").Length - 1);
    }

    [Fact]
    public void ParseMapsSnapshotsByPositionAndSkipsErrorOrUnrecognizedEntries()
    {
        const string json = """
            [
              {
                "name": "Mod One",
                "mdate": 1700000000,
                "Preview().sSubFeedImageUrl()": "https://images.gamebanana.com/img/1.jpg",
                "Url().sProfileUrl()": "https://gamebanana.com/mods/10"
              },
              {
                "error": "[itemid] `999` doesn't exist",
                "error_code": "INVALID_PARAMS"
              },
              {
                "name": "Mod Three",
                "mdate": 0,
                "Preview().sSubFeedImageUrl()": "javascript:alert(1)",
                "Url().sProfileUrl()": "not-a-url"
              },
              {
                "unknown_field": 1
              }
            ]
            """;

        IReadOnlyDictionary<int, GameBananaModUpdateSnapshot> parsed = GameBananaUpdateChecker.Parse(json, [10, 999, 30, 40]);
        Assert.Equal(2, parsed.Count);

        GameBananaModUpdateSnapshot ten = parsed[10];
        Assert.Equal("Mod One", ten.Title);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000).ToLocalTime(), ten.UpdatedAt);
        Assert.Equal("https://images.gamebanana.com/img/1.jpg", ten.PreviewUrl);
        Assert.Equal("https://gamebanana.com/mods/10", ten.ProfileUrl);

        GameBananaModUpdateSnapshot thirty = parsed[30];
        Assert.Equal("Mod Three", thirty.Title);
        Assert.Null(thirty.UpdatedAt);
        Assert.Null(thirty.PreviewUrl);
        Assert.Equal("https://gamebanana.com/mods/30", thirty.ProfileUrl);

        Assert.False(parsed.ContainsKey(999));
        Assert.False(parsed.ContainsKey(40));
    }

    [Theory]
    [InlineData("""[{"name":"Only One"}]""")]
    [InlineData("""{"name":"Not An Array"}""")]
    [InlineData("""[{"name":"1"},{"name":"2"},{"name":"3"}]""")]
    public void ParseRejectsMismatchedResponses(string json)
        => Assert.Throws<InvalidDataException>(() => GameBananaUpdateChecker.Parse(json, [1, 2]));

    [Fact]
    public async Task FetchAllAsyncDeduplicatesChunksAndIsolatesTransientBatchFailures()
    {
        int calls = 0;
        var failedBatches = new List<int>();
        using var handler = new StubHandler((request, _) =>
        {
            int call = Interlocked.Increment(ref calls);
            if (call == 2)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            }

            int[] requestedIds = ExtractItemIds(request.RequestUri!);
            string json = "[" + string.Join(",", requestedIds.Select(id =>
                $$"""{"name":"Mod {{id}}","mdate":1700000000,"Url().sProfileUrl()":"https://gamebanana.com/mods/{{id}}"}""")) + "]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });
        using var client = new HttpClient(handler);

        // 52 distinct positive IDs + duplicates + invalid <= 0 => 3 batches (25, 25, 2); batch 2 fails transiently.
        int[] ids = [0, -5, 1, 1, .. Enumerable.Range(1, 52)];
        Dictionary<int, GameBananaModUpdateSnapshot> results = await GameBananaUpdateChecker.FetchAllAsync(
            client,
            ids,
            onBatchFailed: (batch, _) => failedBatches.Add(batch.Count));

        Assert.Equal(3, calls);
        Assert.Equal([25], failedBatches);
        Assert.Equal(27, results.Count);
        Assert.True(results.ContainsKey(1));
        Assert.False(results.ContainsKey(26));
        Assert.True(results.ContainsKey(52));

        // Empty or non-positive input sends no requests.
        Assert.Empty(await GameBananaUpdateChecker.FetchAllAsync(client, [0, -1]));
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task FetchBatchAsyncRetriesOnceWithinBudgetAndStopsImmediatelyWhenRetryAfterExceedsBudget()
    {
        var delays = new List<TimeSpan>();
        int calls = 0;
        using var handler = new StubHandler((request, _) =>
        {
            int call = Interlocked.Increment(ref calls);
            if (call == 1)
            {
                var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                limited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(4));
                return Task.FromResult(limited);
            }

            if (call == 2)
            {
                int[] ids = ExtractItemIds(request.RequestUri!);
                string json = "[" + string.Join(",", ids.Select(id => $$"""{"name":"Mod {{id}}","mdate":1700000000}""")) + "]";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                });
            }

            // Server asks for 60s via HTTP-date (exceeds 10s retry budget) => must not resend early.
            var longLimit = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            longLimit.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddSeconds(60));
            return Task.FromResult(longLimit);
        });
        using var client = new HttpClient(handler);

        var failed = new List<Exception>();
        // 3 batches (25 + 25 + 5): batch 1 succeeds after 1 retry; batch 2 stops immediately; batch 3 is skipped.
        Dictionary<int, GameBananaModUpdateSnapshot> results = await GameBananaUpdateChecker.FetchAllAsync(
            client,
            Enumerable.Range(1, 55).ToArray(),
            onBatchFailed: (_, ex) => failed.Add(ex),
            delay: (wait, _) =>
            {
                delays.Add(wait);
                return Task.CompletedTask;
            });

        Assert.Equal(25, results.Count);
        Assert.Equal(3, calls); // batch1 attempt1 (429 4s), batch1 attempt2 (200), batch2 attempt1 (429 60s -> no early retry)
        Assert.Equal([TimeSpan.FromSeconds(4)], delays);
        OnlineRateLimitException limitEx = Assert.IsType<OnlineRateLimitException>(Assert.Single(failed));
        Assert.True(limitEx.RetryAfter > TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task FetchAllAsyncIsolatesMalformedUtf8ToAffectedBatch()
    {
        int calls = 0;
        var failed = new List<Exception>();
        using var handler = new StubHandler((request, _) =>
        {
            int call = Interlocked.Increment(ref calls);
            if (call == 1)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([0xFF, 0xFE, 0xFD])
                });
            }

            int[] ids = ExtractItemIds(request.RequestUri!);
            string json = "[" + string.Join(",", ids.Select(id => $$"""{"name":"Mod {{id}}","mdate":1700000000}""")) + "]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });
        using var client = new HttpClient(handler);

        Dictionary<int, GameBananaModUpdateSnapshot> results = await GameBananaUpdateChecker.FetchAllAsync(
            client,
            Enumerable.Range(1, 30).ToArray(),
            onBatchFailed: (_, ex) => failed.Add(ex));

        Assert.Equal(2, calls);
        Assert.IsType<DecoderFallbackException>(Assert.Single(failed));
        Assert.Equal(5, results.Count);
        Assert.True(results.ContainsKey(26));
    }

    [Fact]
    public async Task FetchBatchAsyncEnforcesTimeoutAndSizeLimit()
    {
        using var slowHandler = new StubHandler(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var slowClient = new HttpClient(slowHandler);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            GameBananaUpdateChecker.FetchBatchAsync(slowClient, [1], requestTimeout: TimeSpan.Zero));
        await Assert.ThrowsAsync<TimeoutException>(() =>
            GameBananaUpdateChecker.FetchBatchAsync(slowClient, [1], requestTimeout: TimeSpan.FromMilliseconds(50)));

        using var hugeHandler = new StubHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([])
            };
            response.Content.Headers.ContentLength = GameBananaMetadataService.DefaultMaxBytes + 1;
            return Task.FromResult(response);
        });
        using var hugeClient = new HttpClient(hugeHandler);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            GameBananaUpdateChecker.FetchBatchAsync(hugeClient, [1]));
    }

    [Fact]
    public void ParseIsolatesEntryWithUnpairedSurrogateWithoutFailingBatch()
    {
        const string json = """
            [
              { "name": "Bad \uD800 Title", "mdate": 1700000000 },
              { "name": "Healthy Mod", "mdate": 1700000100, "Url().sProfileUrl()": "https://gamebanana.com/mods/202" }
            ]
            """;

        IReadOnlyDictionary<int, GameBananaModUpdateSnapshot> results = GameBananaUpdateChecker.Parse(json, [101, 202]);

        Assert.False(results.ContainsKey(101));
        Assert.True(results.TryGetValue(202, out GameBananaModUpdateSnapshot? healthy));
        Assert.Equal("Healthy Mod", healthy!.Title);
        Assert.Equal("https://gamebanana.com/mods/202", healthy.ProfileUrl);
    }

    private static int[] ExtractItemIds(Uri uri)
        => uri.Query.TrimStart('?').Split('&')
            .Where(part => part.StartsWith("itemid%5B%5D=", StringComparison.Ordinal))
            .Select(part => int.Parse(part["itemid%5B%5D=".Length..], System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => respond(request, cancellationToken);
    }
}

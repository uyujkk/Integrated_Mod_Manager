using System.Net;
using System.Text;
using System.Text.Json;
using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests;

public sealed class TextTranslationClientTests
{
    private static HttpResponseMessage TranslationResponse(string translated)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new object[]
            {
                new object[] { new object[] { translated, "src" } }
            }), Encoding.UTF8, "application/json")
        };

    [Fact]
    public async Task TranslateBatchAsyncCombinesUniqueItemsIntoOneRequest()
    {
        int calls = 0;
        using var handler = new StubHandler((request, _) =>
        {
            calls++;
            string query = Uri.UnescapeDataString(request.RequestUri!.Query);
            string q = query.Split("&q=")[1];
            string translated = string.Join(" [[[IMM_SEG]]] ",
                q.Split("[[[IMM_SEG]]]", StringSplitOptions.TrimEntries).Select(item => "ZH:" + item));
            return Task.FromResult(TranslationResponse(translated));
        });
        using var client = new HttpClient(handler);

        IReadOnlyList<string> results = await TextTranslationClient.TranslateBatchAsync(
            client,
            ["Toggle hat", "", "Toggle hat", "Switch weapon"],
            "zh-CN");

        Assert.Equal(1, calls);
        Assert.Equal(["ZH:Toggle hat", "", "ZH:Toggle hat", "ZH:Switch weapon"], results);
        Assert.Empty(await TextTranslationClient.TranslateBatchAsync(client, [], "zh-CN"));
        Assert.Equal(["", "  "], await TextTranslationClient.TranslateBatchAsync(client, ["", "  "], "zh-CN"));
    }

    [Fact]
    public async Task TranslateBatchAsyncChoosesCollisionFreeMarkerAndMatchesCaseInsensitively()
    {
        string? observedQuery = null;
        int calls = 0;
        using var handler = new StubHandler((request, _) =>
        {
            Interlocked.Increment(ref calls);
            string q = Uri.UnescapeDataString(request.RequestUri!.Query).Split("&q=")[1];
            observedQuery = q;
            string translated = string.Join("\n[[[imm_seg_2]]]\n",
                q.Split("[[[IMM_SEG_2]]]", StringSplitOptions.TrimEntries).Select(item => "ZH:" + item));
            return Task.FromResult(TranslationResponse(translated));
        });
        using var client = new HttpClient(handler);

        string[] inputs =
        [
            "Contains [[[IMM_SEG]]] literal",
            "Also mentions [[[imm_seg_1]]] inside description\n\nSecond paragraph"
        ];
        Assert.Equal("[[[IMM_SEG_2]]]", TextTranslationClient.SelectBatchMarker(inputs));

        IReadOnlyList<TranslationOutcome> outcomes = await TextTranslationClient.TranslateBatchWithStatusAsync(
            client,
            inputs,
            "zh-CN");

        Assert.Equal(1, calls);
        Assert.Contains("[[[IMM_SEG_2]]]", observedQuery);
        Assert.Equal(new TranslationOutcome("ZH:Contains [[[IMM_SEG]]] literal", true), outcomes[0]);
        Assert.Equal(new TranslationOutcome("ZH:Also mentions [[[imm_seg_1]]] inside description\n\nSecond paragraph", true), outcomes[1]);
    }

    [Fact]
    public async Task TranslateBatchAsyncFallsBackWhenServerDropsSeparatorAndPreservesPartialSuccesses()
    {
        int calls = 0;
        using var handler = new StubHandler((request, _) =>
        {
            int call = Interlocked.Increment(ref calls);
            if (call == 1)
            {
                return Task.FromResult(TranslationResponse("merged without marker"));
            }

            string q = Uri.UnescapeDataString(request.RequestUri!.Query).Split("&q=")[1];
            if (q == "FailMe")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            return Task.FromResult(TranslationResponse("OK:" + q));
        });
        using var client = new HttpClient(handler);

        IReadOnlyList<TranslationOutcome> outcomes = await TextTranslationClient.TranslateBatchWithStatusAsync(
            client,
            ["One", "FailMe", "Two"],
            "zh-CN");

        Assert.Equal(4, calls);
        Assert.Equal(new TranslationOutcome("OK:One", true), outcomes[0]);
        Assert.Equal(new TranslationOutcome("FailMe", false), outcomes[1]);
        Assert.Equal(new TranslationOutcome("OK:Two", true), outcomes[2]);
    }

    [Fact]
    public async Task TranslateBatchAsyncFallsBackWhenCombinedRequestFails()
    {
        int calls = 0;
        using var handler = new StubHandler((request, _) =>
        {
            int call = Interlocked.Increment(ref calls);
            if (call == 1)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestUriTooLong));
            }

            string q = Uri.UnescapeDataString(request.RequestUri!.Query).Split("&q=")[1];
            return Task.FromResult(TranslationResponse("OK:" + q));
        });
        using var client = new HttpClient(handler);

        IReadOnlyList<TranslationOutcome> outcomes = await TextTranslationClient.TranslateBatchWithStatusAsync(
            client,
            ["Alpha", "Beta"],
            "zh-CN");

        Assert.Equal(3, calls);
        Assert.Equal(new TranslationOutcome("OK:Alpha", true), outcomes[0]);
        Assert.Equal(new TranslationOutcome("OK:Beta", true), outcomes[1]);
    }

    [Fact]
    public async Task TranslateWithStatusAsyncMarksMalformedResponseAsUntranslated()
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("[]", Encoding.UTF8, "application/json")
        }));
        using var client = new HttpClient(handler);

        TranslationOutcome outcome = await TextTranslationClient.TranslateWithStatusAsync(client, "Original", "zh-CN");
        Assert.Equal(new TranslationOutcome("Original", false), outcome);
    }

    [Fact]
    public async Task TranslateBatchAsyncSplitsChunksExceedingMaxLength()
    {
        int calls = 0;
        using var handler = new StubHandler((request, _) =>
        {
            Interlocked.Increment(ref calls);
            string q = Uri.UnescapeDataString(request.RequestUri!.Query).Split("&q=")[1];
            return Task.FromResult(TranslationResponse(q));
        });
        using var client = new HttpClient(handler);

        string longA = new('a', 1800);
        string longB = new('b', 1800);
        IReadOnlyList<string> results = await TextTranslationClient.TranslateBatchAsync(
            client,
            [longA, longB],
            "zh-CN");

        Assert.Equal(2, calls);
        Assert.Equal([longA, longB], results);
    }

    [Fact]
    public async Task TranslateBatchWithStatusPreservesEarlierGroupsWhenLaterSingleItemGroupFails()
    {
        int calls = 0;
        using var handler = new StubHandler((_, _) =>
        {
            int call = Interlocked.Increment(ref calls);
            if (call == 2)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
            }

            return Task.FromResult(TranslationResponse("OK-FIRST"));
        });
        using var client = new HttpClient(handler);

        string longA = new('a', 1800);
        string longB = new('b', 1800);
        IReadOnlyList<TranslationOutcome> outcomes = await TextTranslationClient.TranslateBatchWithStatusAsync(
            client,
            [longA, longB],
            "zh-CN");

        Assert.Equal(2, calls);
        Assert.Equal(new TranslationOutcome("OK-FIRST", true), outcomes[0]);
        Assert.Equal(new TranslationOutcome(longB, false), outcomes[1]);
    }

    [Fact]
    public async Task TranslateBatchWithStatusDoesNotAmplifyRateLimitedRequests()
    {
        int calls = 0;
        using var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        });
        using var client = new HttpClient(handler);

        IReadOnlyList<TranslationOutcome> outcomes = await TextTranslationClient.TranslateBatchWithStatusAsync(
            client,
            ["Summary", "Description", "Toggle hair"],
            "zh-CN");

        Assert.Equal(1, calls);
        Assert.Equal(new TranslationOutcome("Summary", false), outcomes[0]);
        Assert.Equal(new TranslationOutcome("Description", false), outcomes[1]);
        Assert.Equal(new TranslationOutcome("Toggle hair", false), outcomes[2]);

        // Rate-limiting on a single-item group also stops later batch groups.
        calls = 0;
        string longA = new('a', 1800);
        string longB = new('b', 1800);
        IReadOnlyList<TranslationOutcome> multiGroupOutcomes = await TextTranslationClient.TranslateBatchWithStatusAsync(
            client,
            [longA, longB],
            "zh-CN");

        Assert.Equal(1, calls);
        Assert.Equal(new TranslationOutcome(longA, false), multiGroupOutcomes[0]);
        Assert.Equal(new TranslationOutcome(longB, false), multiGroupOutcomes[1]);
    }

    [Fact]
    public async Task TranslateItemsIndividuallyWithStatusRunsSequentiallyRetriesOnceAndPreservesPartialSuccesses()
    {
        int calls = 0;
        int inFlight = 0;
        int maxInFlight = 0;
        int flakyAttempts = 0;
        using var handler = new StubHandler(async (request, _) =>
        {
            int current = Interlocked.Increment(ref inFlight);
            maxInFlight = Math.Max(maxInFlight, current);
            try
            {
                await Task.Yield();
                Interlocked.Increment(ref calls);
                string q = Uri.UnescapeDataString(request.RequestUri!.Query).Split("&q=")[1];
                Assert.DoesNotContain("[[[IMM_SEG]]]", q);
                if (q == "FailAlways")
                {
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                }

                if (q == "FlakyOnce" && Interlocked.Increment(ref flakyAttempts) == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.BadGateway);
                }

                return TranslationResponse("ZH:" + q);
            }
            finally
            {
                Interlocked.Decrement(ref inFlight);
            }
        });
        using var client = new HttpClient(handler);

        IReadOnlyList<TranslationOutcome> outcomes = await TextTranslationClient.TranslateItemsIndividuallyWithStatusAsync(
            client,
            ["Toggle hat", "", "Toggle hat", "FlakyOnce", "FailAlways", "Switch weapon"],
            "zh-CN");

        // 4 unique items initially + 1 retry each for FlakyOnce and FailAlways = 6 sequential calls.
        Assert.Equal(6, calls);
        Assert.Equal(1, maxInFlight);
        Assert.Equal(new TranslationOutcome("ZH:Toggle hat", true), outcomes[0]);
        Assert.Equal(new TranslationOutcome("", false), outcomes[1]);
        Assert.Equal(new TranslationOutcome("ZH:Toggle hat", true), outcomes[2]);
        Assert.Equal(new TranslationOutcome("ZH:FlakyOnce", true), outcomes[3]);
        Assert.Equal(new TranslationOutcome("FailAlways", false), outcomes[4]);
        Assert.Equal(new TranslationOutcome("ZH:Switch weapon", true), outcomes[5]);
        Assert.Empty(await TextTranslationClient.TranslateItemsIndividuallyWithStatusAsync(client, [], "zh-CN"));
        Assert.Equal([new TranslationOutcome("  ", false)], await TextTranslationClient.TranslateItemsIndividuallyWithStatusAsync(client, ["  "], "zh-CN"));
    }

    [Fact]
    public async Task TranslateItemsIndividuallyWithStatusShortCircuitsAfterRateLimitAndHonorsCancellation()
    {
        int calls = 0;
        using var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        });
        using var client = new HttpClient(handler);

        string[] items = Enumerable.Range(1, 10).Select(i => $"Action {i}").ToArray();
        IReadOnlyList<TranslationOutcome> outcomes = await TextTranslationClient.TranslateItemsIndividuallyWithStatusAsync(
            client,
            items,
            "zh-CN");

        Assert.Equal(1, calls);
        Assert.All(outcomes, outcome => Assert.False(outcome.IsTranslated));

        // A 429 during the transient retry pass also stops immediately without retrying further failed items.
        calls = 0;
        using var retryRateLimitHandler = new StubHandler((_, _) =>
        {
            int call = Interlocked.Increment(ref calls);
            return Task.FromResult(new HttpResponseMessage(call <= 2 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.TooManyRequests));
        });
        using var retryRateLimitClient = new HttpClient(retryRateLimitHandler);

        IReadOnlyList<TranslationOutcome> retryOutcomes = await TextTranslationClient.TranslateItemsIndividuallyWithStatusAsync(
            retryRateLimitClient,
            ["First", "Second"],
            "zh-CN");

        Assert.Equal(3, calls);
        Assert.All(retryOutcomes, outcome => Assert.False(outcome.IsTranslated));

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            TextTranslationClient.TranslateItemsIndividuallyWithStatusAsync(client, ["One", "Two"], "zh-CN", canceled.Token));
    }

    [Fact]
    public async Task TranslationStopsImmediatelyOnTimeoutAndConnectionFailureWithoutRetryingRemainingItems()
    {
        // Connection-level HttpRequestException (StatusCode == null) stops sequential translation after 1 request.
        int calls = 0;
        bool sawRotateOption = false;
        using var connectionFailureHandler = new StubHandler((request, _) =>
        {
            Interlocked.Increment(ref calls);
            sawRotateOption = request.Options.TryGetValue(OnlineHttpClientFactory.RotateConnectionOnRateLimitOption, out bool rotate) && rotate;
            throw new HttpRequestException("Host unreachable");
        });
        using var connectionFailureClient = new HttpClient(connectionFailureHandler);

        IReadOnlyList<TranslationOutcome> sequentialConnectionOutcomes = await TextTranslationClient.TranslateItemsIndividuallyWithStatusAsync(
            connectionFailureClient,
            ["Summary", "Description", "Toggle hair"],
            "zh-CN");
        Assert.Equal(1, calls);
        Assert.True(sawRotateOption);
        Assert.All(sequentialConnectionOutcomes, outcome => Assert.False(outcome.IsTranslated));

        // Same connection-level failure stops batch translation immediately without per-item fallback.
        calls = 0;
        IReadOnlyList<TranslationOutcome> batchConnectionOutcomes = await TextTranslationClient.TranslateBatchWithStatusAsync(
            connectionFailureClient,
            ["Summary", "Description", "Toggle hair"],
            "zh-CN");
        Assert.Equal(1, calls);
        Assert.All(batchConnectionOutcomes, outcome => Assert.False(outcome.IsTranslated));

        // Per-request timeout stops both sequential and batch translation after 1 request, preserving earlier successes.
        calls = 0;
        using var timeoutHandler = new StubHandler(async (request, token) =>
        {
            int call = Interlocked.Increment(ref calls);
            string q = Uri.UnescapeDataString(request.RequestUri!.Query).Split("&q=")[1];
            if (call == 1 && q == "FirstOk")
            {
                return TranslationResponse("ZH:FirstOk");
            }

            await Task.Delay(TimeSpan.FromSeconds(5), token);
            return TranslationResponse("never");
        });
        using var timeoutClient = new HttpClient(timeoutHandler);

        IReadOnlyList<TranslationOutcome> sequentialTimeoutOutcomes = await TextTranslationClient.TranslateItemsIndividuallyWithStatusAsync(
            timeoutClient,
            ["FirstOk", "SlowSecond", "NeverThird"],
            "zh-CN",
            requestTimeout: TimeSpan.FromMilliseconds(50));
        Assert.Equal(2, calls);
        Assert.Equal(new TranslationOutcome("ZH:FirstOk", true), sequentialTimeoutOutcomes[0]);
        Assert.Equal(new TranslationOutcome("SlowSecond", false), sequentialTimeoutOutcomes[1]);
        Assert.Equal(new TranslationOutcome("NeverThird", false), sequentialTimeoutOutcomes[2]);

        calls = 0;
        IReadOnlyList<TranslationOutcome> batchTimeoutOutcomes = await TextTranslationClient.TranslateBatchWithStatusAsync(
            timeoutClient,
            ["SlowOne", "SlowTwo"],
            "zh-CN",
            requestTimeout: TimeSpan.FromMilliseconds(50));
        Assert.Equal(1, calls);
        Assert.All(batchTimeoutOutcomes, outcome => Assert.False(outcome.IsTranslated));
    }

    [Fact]
    public async Task TranslationStopsOnAccessRefusalAndDoesNotRetryPermanentClientErrors()
    {
        int calls = 0;
        using var forbiddenHandler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
        });
        using var forbiddenClient = new HttpClient(forbiddenHandler);

        IReadOnlyList<TranslationOutcome> forbiddenOutcomes = await TextTranslationClient.TranslateItemsIndividuallyWithStatusAsync(
            forbiddenClient,
            ["Summary", "Description", "Shortcut"],
            "zh-CN");
        Assert.Equal(1, calls);
        Assert.All(forbiddenOutcomes, outcome => Assert.False(outcome.IsTranslated));

        calls = 0;
        using var badRequestHandler = new StubHandler((request, _) =>
        {
            Interlocked.Increment(ref calls);
            string q = Uri.UnescapeDataString(request.RequestUri!.Query).Split("&q=")[1];
            if (q == "BadItem")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
            }

            return Task.FromResult(TranslationResponse("ZH:" + q));
        });
        using var badRequestClient = new HttpClient(badRequestHandler);

        IReadOnlyList<TranslationOutcome> badRequestOutcomes = await TextTranslationClient.TranslateItemsIndividuallyWithStatusAsync(
            badRequestClient,
            ["BadItem", "GoodItem"],
            "zh-CN");
        Assert.Equal(2, calls);
        Assert.Equal(new TranslationOutcome("BadItem", false), badRequestOutcomes[0]);
        Assert.Equal(new TranslationOutcome("ZH:GoodItem", true), badRequestOutcomes[1]);
    }

    [Fact]
    public async Task TranslateLongTextReportsMixedChunkResultsAsPartiallyTranslated()
    {
        int calls = 0;
        using var handler = new StubHandler((_, _) =>
        {
            int call = Interlocked.Increment(ref calls);
            if (call == 1)
            {
                return Task.FromResult(TranslationResponse("第一段译文"));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json")
            });
        });
        using var client = new HttpClient(handler);

        string longText = new string('a', 1800) + "\n\n" + new string('b', 1800);
        TranslationOutcome outcome = await TextTranslationClient.TranslateLongTextWithStatusAsync(client, longText, "zh-CN");

        Assert.Equal(2, calls);
        Assert.False(outcome.IsTranslated);
        Assert.True(outcome.IsPartiallyTranslated);
        Assert.StartsWith("第一段译文", outcome.Text);
        Assert.Contains(new string('b', 1800), outcome.Text);
    }

    [Fact]
    public async Task TranslateBatchSizesChunksUsingSelectedCollisionFreeMarker()
    {
        var observedLengths = new List<int>();
        using var handler = new StubHandler((request, _) =>
        {
            string q = Uri.UnescapeDataString(request.RequestUri!.Query).Split("&q=")[1];
            observedLengths.Add(q.Length);
            return Task.FromResult(TranslationResponse(q));
        });
        using var client = new HttpClient(handler);

        // First item forces [[[IMM_SEG_1]]] (separator length 17 instead of 15).
        // Combined with the default 15-char separator it would look like 2500, but with the actual 17-char separator it is 2502 and must split.
        string first = "[[[IMM_SEG]]]" + new string('x', 1200);
        string second = new string('y', TextTranslationClient.MaxChunkLength - first.Length - 15);
        Assert.Equal(TextTranslationClient.MaxChunkLength, first.Length + 15 + second.Length);

        IReadOnlyList<TranslationOutcome> outcomes = await TextTranslationClient.TranslateBatchWithStatusAsync(
            client,
            [first, second],
            "zh-CN");

        Assert.Equal(2, observedLengths.Count);
        Assert.All(observedLengths, length => Assert.True(length <= TextTranslationClient.MaxChunkLength));
        Assert.All(outcomes, outcome => Assert.True(outcome.IsTranslated));
    }

    [Fact]
    public async Task TranslateAsyncEnforcesPerRequestTimeoutAndHonorsCallerCancellation()
    {
        using var handler = new StubHandler(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            return TranslationResponse("never");
        });
        using var client = new HttpClient(handler);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            TextTranslationClient.TranslateAsync(client, "hello", "zh-CN", requestTimeout: TimeSpan.Zero));

        await Assert.ThrowsAsync<TimeoutException>(() =>
            TextTranslationClient.TranslateAsync(client, "hello", "zh-CN", requestTimeout: TimeSpan.FromMilliseconds(60)));

        using var callerCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(40));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            TextTranslationClient.TranslateAsync(client, "hello", "zh-CN", callerCts.Token, requestTimeout: TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void OnlineTranslationCacheEvictsLeastRecentlyUsedAndNormalizesLanguage()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineTranslationCache(0));

        var cache = new OnlineTranslationCache(capacity: 2);
        Assert.False(cache.TryGet("", "hi", out _));
        Assert.False(cache.TryGet("zh-CN", " ", out _));
        cache.Set("zh-CN", "hi", "");
        Assert.Equal(0, cache.Count);

        cache.Set("zh-CN", "a", "甲");
        cache.Set("zh-CN", "b", "乙");
        Assert.True(cache.TryGet("ZH-cn", "a", out string hitA));
        Assert.Equal("甲", hitA);

        // "a" was promoted, so "b" is evicted next.
        cache.Set("zh-CN", "c", "丙");
        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGet("zh-CN", "a", out _));
        Assert.False(cache.TryGet("zh-CN", "b", out _));
        Assert.True(cache.TryGet("zh-CN", "c", out string hitC));
        Assert.Equal("丙", hitC);

        // Overwriting existing key updates value and promotes it.
        cache.Set("zh-CN", "a", "甲2");
        cache.Set("zh-CN", "d", "丁");
        Assert.True(cache.TryGet("zh-CN", "a", out string updatedA));
        Assert.Equal("甲2", updatedA);
        Assert.False(cache.TryGet("zh-CN", "c", out _));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => respond(request, cancellationToken);
    }
}

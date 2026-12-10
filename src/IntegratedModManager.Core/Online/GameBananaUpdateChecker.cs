using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace IntegratedModManager.Core.Online;

/// <summary>Minimal GameBanana metadata needed to check whether a tracked Mod has an update.</summary>
public sealed record GameBananaModUpdateSnapshot(
    int ItemId,
    string Title,
    DateTimeOffset? UpdatedAt,
    string? PreviewUrl,
    string ProfileUrl);

/// <summary>
/// Checks tracked GameBanana Mods for updates in batches via <c>Core/Item/Data</c> instead of one
/// full-card request per Mod. A deleted or invalid Mod yields an error entry without failing its batch.
/// </summary>
public static class GameBananaUpdateChecker
{
    // 25 items with four fields keep the query string near 2.9 KB, safe for proxies and servers.
    public const int MaxBatch = 25;
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(30);
    private const string UpdateFields = "name,mdate,Preview().sSubFeedImageUrl(),Url().sProfileUrl()";
    private static readonly string EncodedUpdateFields = Uri.EscapeDataString(UpdateFields);
    private static readonly TimeSpan DefaultRateLimitRetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxRateLimitRetryDelay = TimeSpan.FromSeconds(10);

    public static string BatchUrl(IReadOnlyList<int> itemIds)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        if (itemIds.Count is 0 or > MaxBatch)
        {
            throw new ArgumentOutOfRangeException(nameof(itemIds));
        }

        var url = new StringBuilder("https://api.gamebanana.com/Core/Item/Data?");
        foreach (int id in itemIds)
        {
            if (id <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(itemIds));
            }

            url.Append("itemtype%5B%5D=Mod&itemid%5B%5D=")
                .Append(id.ToString(CultureInfo.InvariantCulture))
                .Append("&fields%5B%5D=")
                .Append(EncodedUpdateFields)
                .Append('&');
        }

        return url.Append("return_keys=true&format=json_min").ToString();
    }

    /// <summary>
    /// Fetches update snapshots for all distinct positive <paramref name="itemIds"/> in batches of <see cref="MaxBatch"/>.
    /// Transient single-batch failures are reported via <paramref name="onBatchFailed"/> without discarding other batches;
    /// persistent HTTP 429 stops remaining batches immediately to respect rate limits.
    /// </summary>
    public static async Task<Dictionary<int, GameBananaModUpdateSnapshot>> FetchAllAsync(
        HttpClient client,
        IReadOnlyList<int> itemIds,
        Action<IReadOnlyList<int>, Exception>? onBatchFailed = null,
        CancellationToken cancellationToken = default,
        TimeSpan? requestTimeout = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(itemIds);

        var results = new Dictionary<int, GameBananaModUpdateSnapshot>();
        int[] uniqueIds = itemIds.Where(id => id > 0).Distinct().ToArray();
        if (uniqueIds.Length == 0)
        {
            return results;
        }

        foreach (int[] batch in uniqueIds.Chunk(MaxBatch))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                IReadOnlyDictionary<int, GameBananaModUpdateSnapshot> page = await FetchBatchAsync(
                    client, batch, cancellationToken, requestTimeout, delay).ConfigureAwait(false);
                foreach (KeyValuePair<int, GameBananaModUpdateSnapshot> pair in page)
                {
                    results[pair.Key] = pair.Value;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OnlineRateLimitException ex)
            {
                onBatchFailed?.Invoke(batch, ex);
                break;
            }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException or JsonException or InvalidDataException or IOException or DecoderFallbackException)
            {
                onBatchFailed?.Invoke(batch, ex);
            }
        }

        return results;
    }

    /// <summary>Fetches one batch of at most <see cref="MaxBatch"/> items with one bounded retry on HTTP 429.</summary>
    public static async Task<IReadOnlyDictionary<int, GameBananaModUpdateSnapshot>> FetchBatchAsync(
        HttpClient client,
        IReadOnlyList<int> batch,
        CancellationToken cancellationToken = default,
        TimeSpan? requestTimeout = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        string requestUrl = BatchUrl(batch);
        TimeSpan timeout = requestTimeout ?? DefaultRequestTimeout;
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(5))
        {
            throw new ArgumentOutOfRangeException(nameof(requestTimeout));
        }

        delay ??= Task.Delay;
        for (int attempt = 0; ; attempt++)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linked.CancelAfter(timeout);
            try
            {
                using HttpResponseMessage response = await client.GetAsync(
                    requestUrl,
                    HttpCompletionOption.ResponseHeadersRead,
                    linked.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    TimeSpan? retryAfter = ResolveRetryAfter(response.Headers.RetryAfter);
                    if (attempt == 0 && (retryAfter is null || retryAfter.Value <= MaxRateLimitRetryDelay))
                    {
                        TimeSpan wait = retryAfter is { } serverDelay && serverDelay > TimeSpan.Zero
                            ? serverDelay
                            : DefaultRateLimitRetryDelay;
                        await delay(wait, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    throw new OnlineRateLimitException(retryAfter);
                }

                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > GameBananaMetadataService.DefaultMaxBytes)
                {
                    throw new InvalidDataException("The update check response exceeds the size limit.");
                }

                using Stream stream = await response.Content.ReadAsStreamAsync(linked.Token).ConfigureAwait(false);
                string json = await GameBananaMetadataService.ReadBoundedJsonAsync(
                    stream,
                    GameBananaMetadataService.DefaultMaxBytes,
                    linked.Token).ConfigureAwait(false);
                return Parse(json, batch);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("The update check request timed out.", ex);
            }
        }
    }

    /// <summary>Maps batch entries back by position. Rejects mismatched array lengths rather than misassigning items.</summary>
    public static IReadOnlyDictionary<int, GameBananaModUpdateSnapshot> Parse(string json, IReadOnlyList<int> itemIds)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() != itemIds.Count)
        {
            throw new InvalidDataException("Update check response does not match the requested items.");
        }

        var results = new Dictionary<int, GameBananaModUpdateSnapshot>();
        int index = 0;
        foreach (JsonElement entry in root.EnumerateArray())
        {
            int itemId = itemIds[index++];
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (entry.TryGetProperty("error", out _)
                || entry.TryGetProperty("error_code", out _)
                || entry.TryGetProperty("_sErrorCode", out _))
            {
                continue;
            }

            try
            {
                bool hasRecognizedField = entry.EnumerateObject().Any(property => property.Name
                    is "name" or "mdate" or "Preview().sSubFeedImageUrl()" or "Url().sProfileUrl()");
                if (!hasRecognizedField)
                {
                    continue;
                }

                string title = GameBananaJson.Text(entry, "name")?.Trim() ?? string.Empty;
                long epoch = GameBananaJson.Int64(entry, "mdate");
                DateTimeOffset? updatedAt = epoch > 0 && epoch <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
                    ? DateTimeOffset.FromUnixTimeSeconds(epoch).ToLocalTime()
                    : null;
                string? rawPreview = GameBananaJson.Text(entry, "Preview().sSubFeedImageUrl()");
                string? previewUrl = GameBananaMetadataParser.IsWebUrl(rawPreview) ? rawPreview : null;
                string? rawProfile = GameBananaJson.Text(entry, "Url().sProfileUrl()");
                string profileUrl = GameBananaMetadataParser.IsWebUrl(rawProfile)
                    ? rawProfile!
                    : $"https://gamebanana.com/mods/{itemId}";

                results[itemId] = new GameBananaModUpdateSnapshot(itemId, title, updatedAt, previewUrl, profileUrl);
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or DecoderFallbackException)
            {
                // Isolate malformed per-entry metadata (e.g. an unpaired UTF-16 surrogate) so sibling entries still parse.
            }
        }

        return results;
    }

    private static TimeSpan? ResolveRetryAfter(System.Net.Http.Headers.RetryConditionHeaderValue? header)
    {
        if (header is null)
        {
            return null;
        }

        if (header.Delta is { } delta)
        {
            return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
        }

        if (header.Date is { } date)
        {
            TimeSpan remaining = date - DateTimeOffset.UtcNow;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }

        return null;
    }
}

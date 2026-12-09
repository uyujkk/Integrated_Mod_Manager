using System.Text;
using System.Text.Json;

namespace IntegratedModManager.Core.Online;

/// <summary>Result of a translation request: the text to show, whether all chunks translated, and whether only a subset of chunks translated.</summary>
public readonly record struct TranslationOutcome(string Text, bool IsTranslated, bool IsPartiallyTranslated = false);

/// <summary>
/// Machine translation of Mod descriptions and character names through the public translate endpoint.
/// Text that cannot be translated comes back unchanged.
/// </summary>
public static class TextTranslationClient
{
    public const int MaxChunkLength = 2500;
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(8);
    private const string BatchMarker = "[[[IMM_SEG]]]";

    /// <summary>Picks a separator marker that does not appear anywhere in <paramref name="batch"/>.</summary>
    public static string SelectBatchMarker(IReadOnlyList<string> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (!ContainsMarker(batch, BatchMarker))
        {
            return BatchMarker;
        }

        for (int suffix = 1; ; suffix++)
        {
            string candidate = $"[[[IMM_SEG_{suffix}]]]";
            if (!ContainsMarker(batch, candidate))
            {
                return candidate;
            }
        }
    }

    private static bool ContainsMarker(IReadOnlyList<string> batch, string marker)
    {
        foreach (string item in batch)
        {
            if (item.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> SplitByMarker(string text, string marker)
    {
        var parts = new List<string>();
        int start = 0;
        while (true)
        {
            int match = text.IndexOf(marker, start, StringComparison.OrdinalIgnoreCase);
            if (match < 0)
            {
                parts.Add(text[start..].Trim());
                break;
            }

            parts.Add(text[start..match].Trim());
            start = match + marker.Length;
        }

        return parts;
    }

    /// <summary>Translates paragraph by paragraph in chunks the endpoint accepts, keeping blank lines between them.</summary>
    public static async Task<string> TranslateLongTextAsync(HttpClient client, string text, string targetLanguage,
        CancellationToken cancellationToken = default, TimeSpan? requestTimeout = null)
        => (await TranslateLongTextWithStatusAsync(client, text, targetLanguage, cancellationToken, requestTimeout).ConfigureAwait(false)).Text;

    /// <summary>Translates paragraph by paragraph and reports whether every chunk produced translated output.</summary>
    public static async Task<TranslationOutcome> TranslateLongTextWithStatusAsync(HttpClient client, string text, string targetLanguage,
        CancellationToken cancellationToken = default, TimeSpan? requestTimeout = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new TranslationOutcome(string.Empty, false);
        }

        var builder = new StringBuilder();
        bool allTranslated = true;
        bool anyTranslated = false;
        foreach (string chunk in SplitForTranslation(text, MaxChunkLength))
        {
            TranslationOutcome translatedChunk = await TranslateWithStatusAsync(client, chunk, targetLanguage, cancellationToken, requestTimeout).ConfigureAwait(false);
            allTranslated &= translatedChunk.IsTranslated;
            anyTranslated |= translatedChunk.IsTranslated || translatedChunk.IsPartiallyTranslated;
            if (builder.Length > 0)
            {
                builder.AppendLine();
                builder.AppendLine();
            }

            builder.Append(translatedChunk.Text.Trim());
        }

        return new TranslationOutcome(builder.ToString().Trim(), allTranslated, !allTranslated && anyTranslated);
    }

    /// <summary>
    /// Translates multiple items in as few HTTP requests as possible using a separator marker,
    /// falling back to sequential single-item requests if the endpoint drops or alters a marker.
    /// </summary>
    public static async Task<IReadOnlyList<string>> TranslateBatchAsync(HttpClient client, IReadOnlyList<string> texts,
        string targetLanguage, CancellationToken cancellationToken = default, TimeSpan? requestTimeout = null)
    {
        IReadOnlyList<TranslationOutcome> outcomes = await TranslateBatchWithStatusAsync(
            client, texts, targetLanguage, cancellationToken, requestTimeout).ConfigureAwait(false);
        return outcomes.Select(outcome => outcome.Text).ToArray();
    }

    /// <summary>
    /// Batch-translates multiple short items and reports per-item translation success so callers only
    /// cache confirmed translations and retain partial successes when a fallback item fails.
    /// </summary>
    public static async Task<IReadOnlyList<TranslationOutcome>> TranslateBatchWithStatusAsync(HttpClient client, IReadOnlyList<string> texts,
        string targetLanguage, CancellationToken cancellationToken = default, TimeSpan? requestTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Count == 0)
        {
            return [];
        }

        (TranslationOutcome[] results, List<string> uniqueOrder, Dictionary<string, List<int>> uniqueMap) = PrepareUniqueInputs(texts);
        if (uniqueOrder.Count == 0)
        {
            return results;
        }

        string batchMarker = SelectBatchMarker(uniqueOrder);
        int separatorLength = batchMarker.Length + 2;
        int cursor = 0;
        while (cursor < uniqueOrder.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = new List<string>();
            int batchLength = 0;
            while (cursor < uniqueOrder.Count)
            {
                string next = uniqueOrder[cursor];
                int addedLength = batch.Count == 0 ? next.Length : separatorLength + next.Length;
                if (batch.Count > 0 && batchLength + addedLength > MaxChunkLength)
                {
                    break;
                }

                batch.Add(next);
                batchLength += addedLength;
                cursor++;
                if (batch.Count == 1 && next.Length >= MaxChunkLength)
                {
                    break;
                }
            }

            (TranslationOutcome[] translatedBatch, bool stopRemaining) = await TranslateBatchGroupAsync(
                client, batch, batchMarker, targetLanguage, cancellationToken, requestTimeout).ConfigureAwait(false);
            ApplyUniqueOutcomes(results, batch, uniqueMap, translatedBatch);
            if (stopRemaining)
            {
                break;
            }
        }

        return results;
    }

    /// <summary>
    /// Translates unique items as independent sequential requests with no separator markers,
    /// preserving partial successes and stopping further requests on HTTP 429, timeouts, or connection failures.
    /// </summary>
    public static async Task<IReadOnlyList<TranslationOutcome>> TranslateItemsIndividuallyWithStatusAsync(
        HttpClient client, IReadOnlyList<string> texts, string targetLanguage,
        CancellationToken cancellationToken = default, TimeSpan? requestTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Count == 0)
        {
            return [];
        }

        (TranslationOutcome[] results, List<string> uniqueOrder, Dictionary<string, List<int>> uniqueMap) = PrepareUniqueInputs(texts);
        if (uniqueOrder.Count == 0)
        {
            return results;
        }

        (TranslationOutcome[] translated, _) = await TranslateUniqueItemsIndividuallyAsync(
            client, uniqueOrder, targetLanguage, cancellationToken, requestTimeout, allowTransientRetry: true).ConfigureAwait(false);
        ApplyUniqueOutcomes(results, uniqueOrder, uniqueMap, translated);
        return results;
    }

    private static (TranslationOutcome[] Results, List<string> UniqueOrder, Dictionary<string, List<int>> UniqueMap) PrepareUniqueInputs(IReadOnlyList<string> texts)
    {
        TranslationOutcome[] results = texts.Select(item => new TranslationOutcome(item, false)).ToArray();
        var uniqueOrder = new List<string>();
        var uniqueMap = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int index = 0; index < texts.Count; index++)
        {
            string item = texts[index];
            if (string.IsNullOrWhiteSpace(item))
            {
                continue;
            }

            if (!uniqueMap.TryGetValue(item, out List<int>? positions))
            {
                positions = [];
                uniqueMap[item] = positions;
                uniqueOrder.Add(item);
            }

            positions.Add(index);
        }

        return (results, uniqueOrder, uniqueMap);
    }

    private static void ApplyUniqueOutcomes(
        TranslationOutcome[] results,
        IReadOnlyList<string> batch,
        Dictionary<string, List<int>> uniqueMap,
        TranslationOutcome[] translatedBatch)
    {
        for (int index = 0; index < batch.Count && index < translatedBatch.Length; index++)
        {
            TranslationOutcome outcome = string.IsNullOrWhiteSpace(translatedBatch[index].Text)
                ? new TranslationOutcome(batch[index], false)
                : translatedBatch[index];
            foreach (int position in uniqueMap[batch[index]])
            {
                results[position] = outcome;
            }
        }
    }

    private static bool ShouldStopOnFailure(Exception exception)
        => exception is TimeoutException
            || (exception is HttpRequestException httpException
                && (httpException.StatusCode is null
                    || httpException.StatusCode is System.Net.HttpStatusCode.TooManyRequests
                        or System.Net.HttpStatusCode.Unauthorized
                        or System.Net.HttpStatusCode.Forbidden
                        or System.Net.HttpStatusCode.ProxyAuthenticationRequired));

    private static bool IsTransientFailure(Exception exception)
        => exception is HttpRequestException { StatusCode: { } status }
            && (status == System.Net.HttpStatusCode.RequestTimeout || (int)status >= 500);

    private static async Task<(TranslationOutcome[] Outcomes, bool StopRemaining)> TranslateBatchGroupAsync(HttpClient client, List<string> batch,
        string marker, string targetLanguage, CancellationToken cancellationToken, TimeSpan? requestTimeout)
    {
        if (batch.Count == 1)
        {
            try
            {
                TranslationOutcome single = await TranslateLongTextWithStatusAsync(client, batch[0], targetLanguage, cancellationToken, requestTimeout).ConfigureAwait(false);
                return ([single], false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ShouldStopOnFailure(ex))
            {
                return ([new TranslationOutcome(batch[0], false)], true);
            }
            catch
            {
                return ([new TranslationOutcome(batch[0], false)], false);
            }
        }

        string joined = string.Join("\n" + marker + "\n", batch);
        try
        {
            TranslationOutcome translatedJoined = await TranslateWithStatusAsync(client, joined, targetLanguage, cancellationToken, requestTimeout).ConfigureAwait(false);
            if (translatedJoined.IsTranslated)
            {
                List<string> parts = SplitByMarker(translatedJoined.Text, marker);
                if (parts.Count == batch.Count)
                {
                    return (parts.Select(part => new TranslationOutcome(part, !string.IsNullOrWhiteSpace(part))).ToArray(), false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ShouldStopOnFailure(ex))
        {
            // Do not amplify rate-limiting, access-refusal, timeouts, or unreachable-endpoint failures with N per-item fallback requests.
            return (batch.Select(item => new TranslationOutcome(item, false)).ToArray(), true);
        }
        catch
        {
            // Batch request failed (e.g. URL too long or transient HTTP status error): fall back to sequential per-item translation.
        }

        return await TranslateUniqueItemsIndividuallyAsync(
            client, batch, targetLanguage, cancellationToken, requestTimeout, allowTransientRetry: false).ConfigureAwait(false);
    }

    private static async Task<(TranslationOutcome[] Outcomes, bool StopRemaining)> TranslateUniqueItemsIndividuallyAsync(
        HttpClient client, IReadOnlyList<string> uniqueItems, string targetLanguage,
        CancellationToken cancellationToken, TimeSpan? requestTimeout, bool allowTransientRetry)
    {
        TranslationOutcome[] outcomes = uniqueItems.Select(item => new TranslationOutcome(item, false)).ToArray();
        List<int>? retryIndices = allowTransientRetry ? [] : null;
        for (int index = 0; index < uniqueItems.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string source = uniqueItems[index];
            try
            {
                TranslationOutcome outcome = await TranslateLongTextWithStatusAsync(client, source, targetLanguage, cancellationToken, requestTimeout).ConfigureAwait(false);
                outcomes[index] = outcome;
                if (!outcome.IsTranslated && !outcome.IsPartiallyTranslated)
                {
                    retryIndices?.Add(index);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ShouldStopOnFailure(ex))
            {
                return (outcomes, true);
            }
            catch (Exception ex)
            {
                // Preserve successful translations for other items; retry only transient server/timeout status errors.
                if (IsTransientFailure(ex))
                {
                    retryIndices?.Add(index);
                }
            }
        }

        if (retryIndices is { Count: > 0 })
        {
            foreach (int index in retryIndices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string source = uniqueItems[index];
                try
                {
                    outcomes[index] = await TranslateLongTextWithStatusAsync(client, source, targetLanguage, cancellationToken, requestTimeout).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ShouldStopOnFailure(ex))
                {
                    return (outcomes, true);
                }
                catch
                {
                    // Keep original text after a single transient retry.
                }
            }
        }

        return (outcomes, false);
    }

    /// <summary>One request with a bounded timeout; the sentences of the reply joined back together.</summary>
    public static async Task<string> TranslateAsync(HttpClient client, string text, string targetLanguage,
        CancellationToken cancellationToken = default, TimeSpan? requestTimeout = null)
        => (await TranslateWithStatusAsync(client, text, targetLanguage, cancellationToken, requestTimeout).ConfigureAwait(false)).Text;

    /// <summary>One request with a bounded timeout, reporting whether translated segments were returned.</summary>
    public static async Task<TranslationOutcome> TranslateWithStatusAsync(HttpClient client, string text, string targetLanguage,
        CancellationToken cancellationToken = default, TimeSpan? requestTimeout = null)
    {
        TimeSpan timeout = requestTimeout ?? DefaultRequestTimeout;
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(requestTimeout));
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);

        string requestUrl = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl={Uri.EscapeDataString(targetLanguage)}&dt=t&q={Uri.EscapeDataString(text)}";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, requestUrl);
            request.Options.Set(OnlineHttpClientFactory.RotateConnectionOnRateLimitOption, true);
            using HttpResponseMessage response = await client.SendAsync(request, linked.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false));
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0 || root[0].ValueKind != JsonValueKind.Array)
            {
                return new TranslationOutcome(text, false);
            }

            var builder = new StringBuilder();
            foreach (JsonElement sentence in root[0].EnumerateArray())
            {
                if (sentence.ValueKind == JsonValueKind.Array && sentence.GetArrayLength() > 0 && sentence[0].ValueKind == JsonValueKind.String)
                {
                    builder.Append(sentence[0].GetString());
                }
            }

            string result = builder.ToString();
            return string.IsNullOrWhiteSpace(result)
                ? new TranslationOutcome(text, false)
                : new TranslationOutcome(result, true);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The translation request timed out.", ex);
        }
    }

    /// <summary>Paragraphs packed into chunks of at most <paramref name="maxChunkLength"/>; a longer paragraph is cut.</summary>
    public static List<string> SplitForTranslation(string text, int maxChunkLength)
    {
        List<string> chunks = [];
        string[] paragraphs = text.Split(["\r\n\r\n", "\n\n"], StringSplitOptions.None);
        var builder = new StringBuilder();

        foreach (string paragraph in paragraphs)
        {
            string current = paragraph.Trim();
            if (string.IsNullOrWhiteSpace(current))
            {
                continue;
            }

            if (builder.Length > 0 && builder.Length + current.Length + 2 > maxChunkLength)
            {
                chunks.Add(builder.ToString());
                builder.Clear();
            }

            if (current.Length > maxChunkLength)
            {
                if (builder.Length > 0)
                {
                    chunks.Add(builder.ToString());
                    builder.Clear();
                }

                for (int index = 0; index < current.Length; index += maxChunkLength)
                {
                    chunks.Add(current.Substring(index, Math.Min(maxChunkLength, current.Length - index)));
                }
                continue;
            }

            if (builder.Length > 0)
            {
                builder.AppendLine();
                builder.AppendLine();
            }
            builder.Append(current);
        }

        if (builder.Length > 0)
        {
            chunks.Add(builder.ToString());
        }

        return chunks.Count == 0 ? [text] : chunks;
    }
}

/// <summary>
/// Bounded, thread-safe in-memory LRU cache for translated UI strings so reopening Mod details or
/// installing a viewed Mod reuses recent translations without repeating network requests.
/// </summary>
public sealed class OnlineTranslationCache
{
    private readonly object _sync = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, string Value)>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Key, string Value)> _order = new();

    public OnlineTranslationCache(int capacity = 256)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
    }

    public int Capacity { get; }

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    public bool TryGet(string targetLanguage, string sourceText, out string translated)
    {
        if (string.IsNullOrWhiteSpace(targetLanguage) || string.IsNullOrWhiteSpace(sourceText))
        {
            translated = string.Empty;
            return false;
        }

        string key = BuildKey(targetLanguage, sourceText);
        lock (_sync)
        {
            if (!_entries.TryGetValue(key, out LinkedListNode<(string Key, string Value)>? node))
            {
                translated = string.Empty;
                return false;
            }

            if (!ReferenceEquals(node, _order.First))
            {
                _order.Remove(node);
                _order.AddFirst(node);
            }

            translated = node.Value.Value;
            return true;
        }
    }

    public void Set(string targetLanguage, string sourceText, string translated)
    {
        if (string.IsNullOrWhiteSpace(targetLanguage) || string.IsNullOrWhiteSpace(sourceText) || string.IsNullOrWhiteSpace(translated))
        {
            return;
        }

        string key = BuildKey(targetLanguage, sourceText);
        lock (_sync)
        {
            if (_entries.TryGetValue(key, out LinkedListNode<(string Key, string Value)>? existing))
            {
                existing.Value = (existing.Value.Key, translated);
                if (!ReferenceEquals(existing, _order.First))
                {
                    _order.Remove(existing);
                    _order.AddFirst(existing);
                }

                return;
            }

            var node = new LinkedListNode<(string Key, string Value)>((key, translated));
            _order.AddFirst(node);
            _entries[key] = node;
            while (_entries.Count > Capacity && _order.Last is { } oldest)
            {
                _order.RemoveLast();
                _entries.Remove(oldest.Value.Key);
            }
        }
    }

    private static string BuildKey(string targetLanguage, string sourceText)
        => string.Concat(targetLanguage.Trim().ToLowerInvariant(), "\0", sourceText);
}

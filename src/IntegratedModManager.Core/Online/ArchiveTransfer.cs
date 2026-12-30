using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.ExceptionServices;
using Microsoft.Win32.SafeHandles;

namespace IntegratedModManager.Core.Online;

/// <summary>How a download is shared out and when it takes a new connection; tests use other values.</summary>
public sealed record OnlineArchiveDownloadOptions
{
    /// <summary>Connections for one file.</summary>
    public int Connections { get; init; } = 4;

    /// <summary>A smaller file comes over one connection.</summary>
    public long SmallestInParts { get; init; } = 8 * 1024 * 1024;

    /// <summary>A connection that is done takes half of what another one still has to get, unless that is less than this.</summary>
    public long SmallestToShare { get; init; } = 2 * 1024 * 1024;

    /// <summary>A connection that sends nothing for so long is given up for a new one, which goes on at the same place.</summary>
    public TimeSpan ReconnectAfter { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a server may take to answer.</summary>
    public TimeSpan AnswerWithin { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Before the second try in a row that brought nothing; then twice as long each time.</summary>
    public TimeSpan Pause { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Tries in a row that may bring nothing.</summary>
    public int FruitlessTries { get; init; } = 6;

    /// <summary>How often it is written down what is still missing.</summary>
    public TimeSpan SaveEvery { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// Brings one file onto the disk. When the server can send parts of it, several connections share the work, one that stalls
/// or breaks is replaced and goes on where it was, and one that is done helps the slowest. Else it is a plain download.
/// </summary>
internal sealed class ArchiveTransfer(HttpClient client, Func<HttpRequestMessage> request, SafeFileHandle file, OnlineArchiveDownloadOptions options,
    TimeSpan patience, Action<long, long> progress, Action<UnfinishedDownload>? save)
{
    private const int BufferSize = 128 * 1024;

    // Beside the first connection of each download. All downloads share these, so that four at once do not open sixteen.
    private static readonly SemaphoreSlim Extra = new(4, 4);

    private readonly object _sync = new();
    private readonly List<Part> _parts = [];
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly CancellationTokenSource _over = new();
    private TimeSpan _reported, _saved;
    private bool _saving;
    private int _working;
    private long _size, _done;
    private string _url = string.Empty, _tag = string.Empty;
    private Exception? _failure;

    /// <summary>The server can send parts, so what is missing can be got later.</summary>
    public bool CanGoOn { get; private set; }

    /// <summary>It did not come in one go; whether the pieces fit is worth a check.</summary>
    public bool IsPieced { get; private set; }

    public long Done { get { lock (_sync) return _done; } }

    public Uri? Address { get; private set; }

    public ContentHeaders Headers { get; private set; } = new(null, null, null);

    public sealed record ContentHeaders(string? FileName, string? MediaType, long? Length);

    private sealed class Part(long at, long end)
    {
        public long At = at, End = end;
        public bool Taken;
    }

    /// <summary>The connection failed, not the disk: another one may do.</summary>
    private sealed class ConnectionException(Exception cause, bool refused = false) : Exception(cause.Message, cause)
    {
        /// <summary>The server answered, but does not want to send this.</summary>
        public bool Refused { get; } = refused;
    }

    /// <summary>The server has another version of the file by now, or does not send parts after all.</summary>
    internal sealed class ChangedException() : IOException("The server no longer sends the same file.");

    public async Task RunAsync(string url, UnfinishedDownload? before, CancellationToken stop)
    {
        _url = url;
        HttpResponseMessage first = await FirstAsync(before, stop).ConfigureAwait(false);
        Part part;
        using (first)
        {
            Address = first.RequestMessage?.RequestUri;
            Headers = new(first.Content.Headers.ContentDisposition?.FileNameStar ?? first.Content.Headers.ContentDisposition?.FileName,
                first.Content.Headers.ContentType?.MediaType, first.Content.Headers.ContentRange?.Length ?? first.Content.Headers.ContentLength);
            _size = Headers.Length ?? 0;
            _tag = TagOf(first);
            if (first.StatusCode == HttpStatusCode.PartialContent && before is not null)
            {
                CanGoOn = IsPieced = true;
                _parts.AddRange(before.Missing.Select(missing => new Part(missing.At, missing.End)));
                _done = before.Done;
            }
            else
            {
                CanGoOn = _size > 0 && _tag.Length > 0 && first.Headers.AcceptRanges.Contains("bytes") && first.Content.Headers.ContentEncoding.Count == 0;
                int count = CanGoOn && _size >= options.SmallestInParts ? Math.Max(1, options.Connections) : 1;
                for (int index = 0; index < count; index++) _parts.Add(new Part(_size * index / count, CanGoOn ? _size * (index + 1) / count : long.MaxValue));
                RandomAccess.SetLength(file, CanGoOn ? _size : 0);
            }
            Save(force: true);
            Report(force: true);

            part = _parts[0];
            part.Taken = true;
            _working = 1;
            int extra = CanGoOn && _size - _done >= options.SmallestInParts ? options.Connections - 1 : 0;
            using CancellationTokenRegistration canceled = stop.Register(_over.Cancel);
            var all = new List<Task> { WorkAsync(part, first) };
            for (int index = 0; index < extra; index++) all.Add(HelpAsync());
            await Task.WhenAll(all).ConfigureAwait(false);
        }
        bool complete = _parts.All(item => item.At >= item.End);
        if (!complete) Save(force: true);
        stop.ThrowIfCancellationRequested();
        if (_failure is not null) ExceptionDispatchInfo.Capture(_failure).Throw();
        if (!complete) throw new HttpRequestException("The download ended before the file was complete.");
        Report(force: true);
    }

    /// <summary>The first answer decides how the file is got. One that does not come is asked for again, a refusal is not.</summary>
    private async Task<HttpResponseMessage> FirstAsync(UnfinishedDownload? before, CancellationToken stop)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                HttpResponseMessage response = await AskAsync(before?.Missing[0].At, before?.Missing[0].End, before?.Tag, attempt, stop).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.PartialContent && before is not null && Fits(response, before.Missing[0].At, before.Size, before.Tag)) return response;
                if (response.StatusCode == HttpStatusCode.OK) return response;
                if (before is not null && (response.IsSuccessStatusCode || response.StatusCode is HttpStatusCode.RequestedRangeNotSatisfiable or HttpStatusCode.PreconditionFailed))
                {
                    // What is there cannot be gone on with. (A server that is only busy says something else, and nothing is lost.)
                    response.Dispose();
                    before = null;
                    continue;
                }
                using (response) response.EnsureSuccessStatusCode();
                throw new HttpRequestException("The server sent a part of the file without being asked for one.");
            }
            catch (Exception ex) when (attempt < 3 && !stop.IsCancellationRequested && ex is TimeoutException or HttpRequestException { StatusCode: null or >= HttpStatusCode.InternalServerError })
            {
                await Task.Delay(options.Pause * attempt, stop).ConfigureAwait(false);
            }
        }
    }

    private async Task<HttpResponseMessage> AskAsync(long? at, long? end, string? tag, int attempt, CancellationToken stop)
    {
        using HttpRequestMessage message = request();
        if (at is not null)
        {
            message.Headers.Range = new RangeHeaderValue(at, end - 1);
            if (EntityTagHeaderValue.TryParse(tag, out EntityTagHeaderValue? entity)) message.Headers.IfRange = new RangeConditionHeaderValue(entity);
            else if (DateTimeOffset.TryParseExact(tag, "r", null, System.Globalization.DateTimeStyles.AssumeUniversal, out DateTimeOffset date)) message.Headers.IfRange = new RangeConditionHeaderValue(date);
        }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(options.AnswerWithin * attempt);
        try { return await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException ex) when (!stop.IsCancellationRequested) { throw new TimeoutException("The server did not answer.", ex); }
    }

    private static string TagOf(HttpResponseMessage response)
        => response.Headers.ETag is { IsWeak: false } entity ? entity.ToString() : response.Content.Headers.LastModified?.ToString("r") ?? string.Empty;

    private static bool Fits(HttpResponseMessage response, long at, long size, string tag)
        => response.Content.Headers.ContentRange is { HasRange: true, HasLength: true } range && range.From == at && range.Length == size
            && (TagOf(response) is { Length: 0 } || TagOf(response) == tag);

    // --- Sharing the work ---

    /// <summary>One more connection, as soon as the other downloads leave one.</summary>
    private async Task HelpAsync()
    {
        try { await Extra.WaitAsync(_over.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        try
        {
            lock (_sync)
            {
                if (_working == 0) return;
                _working++;
            }
            if (Next() is { } part) await WorkAsync(part, null).ConfigureAwait(false);
        }
        finally { Extra.Release(); }
    }

    /// <summary>What a connection does next. Null when there is nothing left for it: then it no longer counts as working.</summary>
    private Part? Next()
    {
        Part? next;
        bool last = false;
        lock (_sync)
        {
            next = _parts.Find(part => !part.Taken && part.At < part.End);
            if (next is null && CanGoOn && _parts.Where(part => part.Taken).MaxBy(part => part.End - part.At) is { } slow
                && slow.End - slow.At >= Math.Max(options.SmallestToShare, 4 * BufferSize))
            {
                // The other connection may be writing at slow.At just now, but never as far as the middle: a buffer is much smaller.
                long middle = slow.At + (slow.End - slow.At) / 2;
                next = new Part(middle, slow.End);
                slow.End = middle;
                _parts.Add(next);
            }
            if (next is null) last = --_working == 0;
            else next.Taken = true;
        }
        // Nobody has to wait for a connection any more.
        if (last) _over.Cancel();
        return next;
    }

    /// <summary>Leaves a part to the other connections; false when there is none.</summary>
    private bool TryLeave(Part part)
    {
        lock (_sync)
        {
            if (_working == 1) return false;
            part.Taken = false;
            _working--;
            return true;
        }
    }

    private async Task WorkAsync(Part first, HttpResponseMessage? response)
    {
        Part? part = first;
        try
        {
            while (part is not null)
            {
                if (!await FillAsync(part, response).ConfigureAwait(false)) return;
                response = null;
                part = Next();
            }
        }
        catch (Exception ex)
        {
            lock (_sync)
            {
                if (ex is not OperationCanceledException) _failure ??= ex;
                _working--;
            }
            _over.Cancel();
        }
    }

    private bool IsAlone { get { lock (_sync) return _working == 1; } }

    /// <summary>Gets all of a part. False when that is left to the other connections, because this one brings nothing.</summary>
    private async Task<bool> FillAsync(Part part, HttpResponseMessage? response)
    {
        for (int fruitless = 0; ;)
        {
            long before = part.At;
            ConnectionException failure;
            try
            {
                if (response is null)
                {
                    IsPieced = true;
                    response = await PartAsync(part, fruitless + 1).ConfigureAwait(false);
                }
                await ReadAsync(response, part, CanGoOn ? TimeSpan.FromTicks(Math.Min(patience.Ticks, options.ReconnectAfter.Ticks << fruitless)) : patience).ConfigureAwait(false);
                return true;
            }
            catch (ConnectionException ex) { failure = ex; }
            finally
            {
                response?.Dispose();
                response = null;
            }
            fruitless = part.At > before ? 0 : fruitless + 1;
            bool givesUp = !CanGoOn || fruitless >= options.FruitlessTries;
            // A server that does not want so many connections is not pressed, as long as there is another one.
            if ((givesUp || failure.Refused) && TryLeave(part)) return false;
            if (givesUp) ExceptionDispatchInfo.Capture(failure.InnerException!).Throw();
            if (fruitless > 0) await Task.Delay(options.Pause * (1 << (fruitless - 1)), _over.Token).ConfigureAwait(false);
        }
    }

    private async Task<HttpResponseMessage> PartAsync(Part part, int attempt)
    {
        long at, end;
        lock (_sync) (at, end) = (part.At, part.End);
        HttpResponseMessage response;
        try { response = await AskAsync(at, end, _tag, attempt, _over.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException) { throw new ConnectionException(ex); }
        if (response.StatusCode == HttpStatusCode.PartialContent && Fits(response, at, _size, _tag)) return response;
        using (response)
        {
            if (response.IsSuccessStatusCode || response.StatusCode is HttpStatusCode.RequestedRangeNotSatisfiable or HttpStatusCode.PreconditionFailed)
                throw IsAlone ? new ChangedException() : new ConnectionException(new ChangedException(), refused: true);
            var refusal = new HttpRequestException($"The server answered {(int)response.StatusCode} ({response.ReasonPhrase}).", null, response.StatusCode);
            bool passes = response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError;
            if (!passes && IsAlone) throw refusal;
            throw new ConnectionException(refusal, refused: true);
        }
    }

    private async Task ReadAsync(HttpResponseMessage response, Part part, TimeSpan silence)
    {
        byte[] buffer = new byte[BufferSize];
        Stream from;
        try { from = await response.Content.ReadAsStreamAsync(_over.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or HttpRequestException) { throw new ConnectionException(ex); }
        await using (from)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_over.Token);
            while (true)
            {
                lock (_sync) if (part.At >= part.End) return;
                int received;
                limit.CancelAfter(silence);
                try { received = await from.ReadAsync(buffer, limit.Token).ConfigureAwait(false); }
                catch (OperationCanceledException ex) when (!_over.IsCancellationRequested)
                {
                    throw new ConnectionException(new TimeoutException("The archive download stalled without receiving data.", ex));
                }
                catch (Exception ex) when (ex is IOException or HttpRequestException) { throw new ConnectionException(ex); }
                limit.CancelAfter(Timeout.InfiniteTimeSpan);

                long at;
                lock (_sync)
                {
                    at = part.At;
                    if (received == 0)
                    {
                        if (CanGoOn) throw new ConnectionException(new HttpRequestException("The connection ended too early."));
                        part.End = at;
                        return;
                    }
                    // Another connection may have taken the rest meanwhile.
                    received = (int)Math.Min(received, part.End - at);
                }
                await RandomAccess.WriteAsync(file, buffer.AsMemory(0, received), at, _over.Token).ConfigureAwait(false);
                lock (_sync)
                {
                    part.At = at + received;
                    _done += received;
                }
                Report(force: false);
                Save(force: false);
            }
        }
    }

    // --- Telling how far it is ---

    private void Report(bool force)
    {
        // Within the lock, so that the numbers only grow.
        lock (_sync)
        {
            if (!force && _watch.Elapsed - _reported < TimeSpan.FromMilliseconds(125)) return;
            _reported = _watch.Elapsed;
            progress(_done, _size);
        }
    }

    private void Save(bool force)
    {
        if (save is null || !CanGoOn) return;
        UnfinishedDownload state;
        lock (_sync)
        {
            if (_saving || !force && _watch.Elapsed - _saved < options.SaveEvery) return;
            _saving = true;
            _saved = _watch.Elapsed;
            state = UnfinishedDownload.Of(_url, _size, _tag, [.. _parts.Where(part => part.At < part.End).OrderBy(part => part.At).Select(part => new MissingPart(part.At, part.End))]);
        }
        try { save(state); }
        // Only a later attempt would miss it.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { lock (_sync) _saving = false; }
    }
}

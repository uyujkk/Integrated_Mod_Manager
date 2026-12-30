using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests;

// Downloads in parts and going on after an interruption, against a server made up here that stalls, breaks off or refuses.
public sealed class ArchiveTransferTests : IDisposable
{
    private const string Url = "https://example.invalid/dl/7";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-transfer-tests", Guid.NewGuid().ToString("N"));
    private readonly byte[] _file = Archive(3_000_000, 1);

    // One that never waits long by itself. A slow machine only makes it reconnect once more.
    private static readonly OnlineArchiveDownloadOptions Quick = new()
    {
        SmallestInParts = 1_000_000, SmallestToShare = 600_000, ReconnectAfter = TimeSpan.FromMilliseconds(400), AnswerWithin = TimeSpan.FromSeconds(20),
        Pause = TimeSpan.FromMilliseconds(10), SaveEvery = TimeSpan.Zero
    };

    public ArchiveTransferTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static byte[] Archive(int size, int seed)
    {
        byte[] bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        new byte[] { 0x50, 0x4B, 0x03, 0x04 }.CopyTo(bytes, 0);
        return bytes;
    }

    private OnlineArchiveDownloadRequest Request(bool keep = true, string? md5 = null)
        => new(Url, "https://example.invalid/mods/7", "mod.zip", "Title", 7, _file.Length, md5, keep);

    private static string Md5(byte[] bytes) => Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();

    private Task<OnlineArchiveDownloadResult> GetAsync(Server server, OnlineArchiveDownloadRequest? request = null, OnlineArchiveDownloadOptions? options = null,
        Action<OnlineArchiveDownloadProgress>? progress = null, CancellationToken stop = default)
        => new OnlineArchiveDownloadService(new HttpClient(server), TimeSpan.FromSeconds(20), options ?? Quick).DownloadAsync(request ?? Request(), _root, progress, stop);

    private void AssertOnlyTheArchive(OnlineArchiveDownloadResult result)
    {
        Assert.Equal(_file.Length, result.BytesRead);
        Assert.True(_file.AsSpan().SequenceEqual(File.ReadAllBytes(result.ArchivePath)), "the file is the one the server has");
        Assert.Equal([result.ArchivePath], Directory.GetFiles(_root));
    }

    [Fact]
    public async Task ALargeFileComesInPartsThatFit()
    {
        var server = new Server(_file);
        var progress = new ConcurrentQueue<long>();
        AssertOnlyTheArchive(await GetAsync(server, Request(md5: Md5(_file)), progress: item => progress.Enqueue(item.BytesRead)));
        Assert.True(server.Asked.Count >= 4, "four connections");
        Assert.Null(server.Asked.First().From);
        // Each goes to the address of the website, which picks the server, and names the version it wants.
        Assert.All(server.Asked.Skip(1), ask => Assert.Equal(Server.Tag, ask.Version));
        Assert.Equal(progress.Order(), progress);
        Assert.Equal(_file.Length, progress.Last());
    }

    [Fact]
    public async Task ASmallFileAndAServerThatSendsNoPartsUseOneConnection()
    {
        var small = new Server(_file);
        AssertOnlyTheArchive(await GetAsync(small, options: Quick with { SmallestInParts = 5_000_000 }));
        Assert.Single(small.Asked);
        File.Delete(Path.Combine(_root, "mod.zip"));
        var plain = new Server(_file) { SendsParts = false };
        AssertOnlyTheArchive(await GetAsync(plain));
        Assert.Single(plain.Asked);
    }

    [Fact]
    public async Task AStalledOrBrokenConnectionIsReplacedAndGoesOnWhereItWas()
    {
        // The first two connections end after 300 000 bytes: one goes silent, one breaks.
        var server = new Server(_file) { Trouble = (number, _) => number switch { 0 => new(300_000, Stalls: true), 1 => new(300_000), _ => null } };
        AssertOnlyTheArchive(await GetAsync(server, options: Quick with { SmallestInParts = 5_000_000 }));
        long?[] from = [.. server.Asked.Select(ask => ask.From)];
        Assert.Equal([null, 300_000, 600_000], from);
    }

    [Fact]
    public async Task AFailedDownloadGoesOnLater()
    {
        // The network is gone after a third of the file.
        var broken = new Server(_file) { Trouble = (number, _) => number == 0 ? new(1_000_000) : new(0) };
        OnlineArchiveDownloadOptions one = Quick with { SmallestInParts = 5_000_000 };
        await Assert.ThrowsAnyAsync<Exception>(() => GetAsync(broken, options: one));
        Assert.True(UnfinishedDownload.Exists(_root, Url));
        Assert.False(File.Exists(Path.Combine(_root, "mod.zip")));

        var server = new Server(_file);
        var progress = new ConcurrentQueue<long>();
        AssertOnlyTheArchive(await GetAsync(server, Request(md5: Md5(_file)), one, item => progress.Enqueue(item.BytesRead)));
        Assert.Equal(1_000_000, server.Asked.Single().From);
        Assert.Equal(1_000_000, progress.First());
        Assert.False(UnfinishedDownload.Exists(_root, Url));
    }

    [Fact]
    public async Task ACanceledDownloadInPartsGoesOnLater()
    {
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GetAsync(new Server(_file) { Pause = 5 }, progress: item => { if (item.BytesRead > 1_000_000) stop.Cancel(); }, stop: stop.Token));
        Assert.True(UnfinishedDownload.Exists(_root, Url));
        var server = new Server(_file);
        long first = -1;
        AssertOnlyTheArchive(await GetAsync(server, Request(md5: Md5(_file)), progress: item => { if (first < 0) first = item.BytesRead; }));
        Assert.True(first > 1_000_000, "what was there counts: " + first);
        Assert.True(server.Sent < _file.Length, "only what was missing is sent: " + server.Sent);
    }

    [Fact]
    public async Task WithoutBeingAskedToNothingIsKept()
    {
        var broken = new Server(_file) { Trouble = (number, _) => number == 0 ? new(1_000_000) : new(0) };
        await Assert.ThrowsAnyAsync<Exception>(() => GetAsync(broken, Request(keep: false), Quick with { SmallestInParts = 5_000_000 }));
        Assert.Empty(Directory.GetFiles(_root));
    }

    [Fact]
    public async Task AnotherVersionOfTheFileStartsAnew()
    {
        var broken = new Server(Archive(3_000_000, 2)) { Version = "\"old\"", Trouble = (number, _) => number == 0 ? new(1_000_000) : new(0) };
        await Assert.ThrowsAnyAsync<Exception>(() => GetAsync(broken, options: Quick with { SmallestInParts = 5_000_000 }));
        Assert.True(UnfinishedDownload.Exists(_root, Url));
        AssertOnlyTheArchive(await GetAsync(new Server(_file)));
    }

    [Fact]
    public async Task ABusyServerDoesNotLoseWhatIsThere()
    {
        OnlineArchiveDownloadOptions one = Quick with { SmallestInParts = 5_000_000 };
        await Assert.ThrowsAnyAsync<Exception>(() => GetAsync(new Server(_file) { Trouble = (number, _) => number == 0 ? new(1_000_000) : new(0) }, options: one));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => GetAsync(new Server(_file) { Refuses = _ => HttpStatusCode.TooManyRequests }, options: one));
        Assert.Equal(HttpStatusCode.TooManyRequests, error.StatusCode);
        Assert.True(UnfinishedDownload.Exists(_root, Url));
    }

    [Fact]
    public async Task AServerThatWantsFewerConnectionsStillSendsAll()
    {
        // Only the first connection and, once that is done, one after the other.
        var server = new Server(_file) { MostAtOnce = 1 };
        AssertOnlyTheArchive(await GetAsync(server, Request(md5: Md5(_file))));
    }

    [Fact]
    public async Task ASlowConnectionIsHelped()
    {
        // The first connection crawls. The others are done soon and take over what it still has to get.
        var server = new Server(_file) { Trouble = (number, _) => number == 0 ? new(long.MaxValue, Slow: 40) : null };
        AssertOnlyTheArchive(await GetAsync(server, Request(md5: Md5(_file))));
        Assert.Contains(server.Asked, ask => ask.From is > 0 and < 750_000);
    }

    [Fact]
    public async Task PiecesThatDoNotFitAreGotAgainInOneGo()
    {
        // One of the servers has damaged data under the same name.
        var server = new Server(_file) { Damages = number => number == 2 };
        AssertOnlyTheArchive(await GetAsync(server, Request(md5: Md5(_file))));
        Assert.Equal(2, server.Asked.Count(ask => ask.From is null));
    }

    [Fact]
    public async Task TwoOfTheSameDownloadDoNotDisturbEachOther()
    {
        var results = await Task.WhenAll(GetAsync(new Server(_file) { Pause = 1 }), GetAsync(new Server(_file) { Pause = 1 }));
        Assert.All(results, result => Assert.True(_file.AsSpan().SequenceEqual(File.ReadAllBytes(result.ArchivePath))));
        Assert.Equal(2, Directory.GetFiles(_root).Length);
    }

    [Fact]
    public async Task WhatIsLeftCanBeRemoved()
    {
        async Task FailAsync() => await Assert.ThrowsAnyAsync<Exception>(() => GetAsync(new Server(_file) { Trouble = (number, _) => number == 0 ? new(1_000_000) : new(0) }, options: Quick with { SmallestInParts = 5_000_000 }));
        await FailAsync();
        string own = Path.Combine(_root, "mine.download");
        File.WriteAllText(own, "the user's");
        UnfinishedDownload.Discard(_root, Url);
        Assert.Equal([own], Directory.GetFiles(_root));

        await FailAsync();
        UnfinishedDownload.DiscardOld(_root, TimeSpan.FromDays(7));
        Assert.True(UnfinishedDownload.Exists(_root, Url));
        File.SetLastWriteTimeUtc(UnfinishedDownload.PathFor(_root, Url), DateTime.UtcNow.AddDays(-8));
        File.SetLastWriteTimeUtc(own, DateTime.UtcNow.AddDays(-8));
        UnfinishedDownload.DiscardOld(_root, TimeSpan.FromDays(7));
        Assert.Equal([own], Directory.GetFiles(_root));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""{"Version":1,"Url":"https://example.invalid/dl/7","Size":3000000,"Tag":"\"v1\"","Missing":[{"At":5,"End":4}]}""")]
    [InlineData("""{"Version":1,"Url":"https://example.invalid/dl/7","Size":3000000,"Tag":"\"v1\"","Missing":[{"At":5,"End":9000000}]}""")]
    [InlineData("""{"Version":1,"Url":"https://example.invalid/dl/8","Size":3000000,"Tag":"\"v1\"","Missing":[{"At":5,"End":3000000}]}""")]
    public async Task ARecordThatCannotBeRightIsNotUsed(string record)
    {
        string partial = UnfinishedDownload.PathFor(_root, Url);
        File.WriteAllBytes(partial, new byte[_file.Length]);
        File.WriteAllText(partial + ".json", record);
        AssertOnlyTheArchive(await GetAsync(new Server(_file)));
    }

    /// <param name="After">Bytes until it happens.</param>
    private sealed record Problem(long After, bool Stalls = false, int Slow = 0);

    private sealed class Server(byte[] file) : HttpMessageHandler
    {
        public const string Tag = "\"v1\"";
        private int _open, _count;
        private long _sent;

        public string Version { get; init; } = Tag;
        public bool SendsParts { get; init; } = true;
        public int Pause { get; init; }
        public int MostAtOnce { get; init; } = int.MaxValue;
        public Func<int, long?, Problem?> Trouble { get; init; } = (_, _) => null;
        public Func<int, HttpStatusCode?> Refuses { get; init; } = _ => null;
        public Func<int, bool> Damages { get; init; } = _ => false;
        public ConcurrentQueue<(long? From, string? Version)> Asked { get; } = [];
        public long Sent => Interlocked.Read(ref _sent);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int number = Interlocked.Increment(ref _count) - 1;
            RangeItemHeaderValue? range = request.Headers.Range?.Ranges.Single();
            string? wanted = request.Headers.IfRange?.EntityTag?.Tag;
            Asked.Enqueue((range?.From, wanted));
            HttpResponseMessage Answer(HttpStatusCode status) => new(status) { RequestMessage = request, Content = new ByteArrayContent([]) };
            if (Refuses(number) is { } refusal) return Task.FromResult(Answer(refusal));
            if (Interlocked.Increment(ref _open) > MostAtOnce)
            {
                Interlocked.Decrement(ref _open);
                return Task.FromResult(Answer(HttpStatusCode.TooManyRequests));
            }
            bool part = SendsParts && range is not null && (wanted is null || wanted == Version);
            long from = part ? range!.From!.Value : 0, end = part ? range!.To!.Value + 1 : file.Length;
            var response = new HttpResponseMessage(part ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StreamContent(new Body(this, from, end, Trouble(number, range?.From), Damages(number)))
            };
            response.Content.Headers.ContentLength = end - from;
            if (part) response.Content.Headers.ContentRange = new(from, end - 1, file.Length);
            if (SendsParts) response.Headers.AcceptRanges.Add("bytes");
            response.Headers.ETag = new(Version);
            return Task.FromResult(response);
        }

        private sealed class Body(Server server, long at, long end, Problem? problem, bool damages) : Stream
        {
            private readonly long _start = at;
            private long _at = at;
            private int _closed;

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (server.Pause > 0) await Task.Delay(server.Pause, cancellationToken);
                long left = end - _at;
                if (problem is not null)
                {
                    long until = problem.After - (_at - _start);
                    if (until <= 0 && problem.Stalls) await Task.Delay(Timeout.Infinite, cancellationToken);
                    if (until <= 0) throw new IOException("Synthetic connection failure");
                    left = Math.Min(left, until);
                    if (problem.Slow > 0) await Task.Delay(problem.Slow, cancellationToken);
                }
                int count = (int)Math.Min(Math.Min(left, buffer.Length), 16_384);
                server.File.AsSpan((int)_at, count).CopyTo(buffer.Span);
                if (damages && count > 0) buffer.Span[0] ^= 0xFF;
                _at += count;
                Interlocked.Add(ref server._sent, count);
                return count;
            }

            protected override void Dispose(bool disposing)
            {
                if (Interlocked.Exchange(ref _closed, 1) == 0) Interlocked.Decrement(ref server._open);
                base.Dispose(disposing);
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        private byte[] File { get; } = file;
    }
}

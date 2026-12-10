using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace IntegratedModManager.Core.Online;

/// <summary>
/// The app's HTTP client. Normally a plain <see cref="HttpClient"/> as always; with the test-only environment variable
/// <see cref="FixturesVariable"/> set to a folder, every request is answered from the synthetic samples in that folder
/// and nothing goes to the network (stage J6: screenshots and UI tests of the Online page).
/// </summary>
public static class OnlineHttpClientFactory
{
    /// <summary>Test fixture mode, for screenshots and UI tests only: the folder of synthetic online samples.</summary>
    public const string FixturesVariable = "IMM_ONLINE_FIXTURES";

    /// <summary>
    /// Request option that disables automatic HTTP content decompression so binary archive downloads
    /// (for example <c>.tar.gz</c> served with <c>Content-Encoding: gzip</c>) preserve their original bytes.
    /// </summary>
    public static readonly HttpRequestOptionsKey<bool> DisableAutomaticDecompressionOption = new("IMM.DisableAutomaticDecompression");

    /// <summary>
    /// Request option that routes the request through an isolated connection pool which is rotated immediately
    /// after an HTTP 429 response, so the next request opens a fresh connection without disturbing other pools.
    /// </summary>
    public static readonly HttpRequestOptionsKey<bool> RotateConnectionOnRateLimitOption = new("IMM.RotateConnectionOnRateLimit");

    /// <summary>The fixture handler for <paramref name="fixturesFolder"/>, or null (the normal HTTP stack) when it is not set.</summary>
    public static OnlineFixtureHandler? FixtureHandler(string? fixturesFolder, Action<string>? log = null)
        => string.IsNullOrWhiteSpace(fixturesFolder) ? null : new OnlineFixtureHandler(fixturesFolder, log);

    /// <param name="proxy">The proxy the client asks on every request (issue #169); null keeps .NET's default, the
    /// system proxy. Fixture mode never reaches the network, so it has no proxy.</param>
    public static HttpClient Create(string userAgent, string? fixturesFolder, Action<string>? log = null, IWebProxy? proxy = null)
    {
        OnlineFixtureHandler? fixtures = FixtureHandler(fixturesFolder, log);
        HttpMessageHandler handler = fixtures is not null
            ? fixtures
            : new SwitchableHttpHandler(proxy);
        var client = new HttpClient(handler);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        return client;
    }
}

/// <summary>
/// Wraps <see cref="SocketsHttpHandler"/> with automatic HTTP compression, bounded connection lifetimes,
/// connect timeouts, and immediate connection-pool rotation when <see cref="SwitchableWebProxy"/> changes.
/// </summary>
internal sealed class SwitchableHttpHandler : HttpMessageHandler
{
    private readonly IWebProxy? _proxy;
    private readonly SwitchableWebProxy? _switchableProxy;
    private readonly object _sync = new();
    private PooledInvoker? _current;
    private PooledInvoker? _rateLimitSensitive;
    private bool _disposed;

    public SwitchableHttpHandler(IWebProxy? proxy)
    {
        _proxy = proxy;
        _switchableProxy = proxy as SwitchableWebProxy;
        if (_switchableProxy is not null)
        {
            _switchableProxy.Changed += OnProxyChanged;
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        bool disableDecompression = request.Options.TryGetValue(OnlineHttpClientFactory.DisableAutomaticDecompressionOption, out bool disabled) && disabled;
        bool rotateOnRateLimit = request.Options.TryGetValue(OnlineHttpClientFactory.RotateConnectionOnRateLimitOption, out bool rotate) && rotate;
        PooledInvoker lease = AcquireInvoker(rotateOnRateLimit);
        try
        {
            HttpMessageInvoker invoker = lease.GetInvoker(disableDecompression, _proxy);
            HttpResponseMessage response = await invoker.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (rotateOnRateLimit && response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                RetirePool(rotateOnRateLimit: true, expected: lease);
            }

            return response;
        }
        finally
        {
            ReleaseInvoker(lease);
        }
    }

    private PooledInvoker AcquireInvoker(bool rateLimitSensitive)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ref PooledInvoker? slot = ref rateLimitSensitive ? ref _rateLimitSensitive : ref _current;
            slot ??= new PooledInvoker();
            slot.ActiveRequests++;
            return slot;
        }
    }

    private void ReleaseInvoker(PooledInvoker lease)
    {
        PooledInvoker? toDispose = null;
        lock (_sync)
        {
            lease.ActiveRequests--;
            if (lease.Retired && lease.ActiveRequests == 0)
            {
                toDispose = lease;
            }
        }

        toDispose?.Dispose();
    }

    private void OnProxyChanged()
    {
        RetirePool(rotateOnRateLimit: false, expected: null);
        RetirePool(rotateOnRateLimit: true, expected: null);
    }

    private void RetirePool(bool rotateOnRateLimit, PooledInvoker? expected)
    {
        PooledInvoker? toDispose = null;
        lock (_sync)
        {
            ref PooledInvoker? slot = ref rotateOnRateLimit ? ref _rateLimitSensitive : ref _current;
            if (slot is null || (expected is not null && !ReferenceEquals(slot, expected)))
            {
                return;
            }

            slot.Retired = true;
            if (slot.ActiveRequests == 0)
            {
                toDispose = slot;
            }

            slot = null;
        }

        toDispose?.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_switchableProxy is not null)
            {
                _switchableProxy.Changed -= OnProxyChanged;
            }

            List<PooledInvoker>? toDispose = null;
            lock (_sync)
            {
                if (!_disposed)
                {
                    _disposed = true;
                    toDispose = [];
                    RetireLocked(ref _current, toDispose);
                    RetireLocked(ref _rateLimitSensitive, toDispose);
                }
            }

            if (toDispose is not null)
            {
                foreach (PooledInvoker item in toDispose)
                {
                    item.Dispose();
                }
            }
        }

        base.Dispose(disposing);
    }

    private static void RetireLocked(ref PooledInvoker? slot, List<PooledInvoker> toDispose)
    {
        if (slot is null)
        {
            return;
        }

        slot.Retired = true;
        if (slot.ActiveRequests == 0)
        {
            toDispose.Add(slot);
        }

        slot = null;
    }

    private static HttpMessageInvoker CreateInnerInvoker(IWebProxy? proxy, DecompressionMethods decompression)
    {
        var socketsHandler = new SocketsHttpHandler
        {
            AutomaticDecompression = decompression,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            EnableMultipleHttp2Connections = true,
            UseProxy = true
        };
        if (proxy is not null)
        {
            socketsHandler.Proxy = proxy;
        }

        return new HttpMessageInvoker(socketsHandler, disposeHandler: true);
    }

    private sealed class PooledInvoker : IDisposable
    {
        private readonly object _createSync = new();
        private HttpMessageInvoker? _compressed;
        private HttpMessageInvoker? _raw;
        public int ActiveRequests;
        public bool Retired;

        public HttpMessageInvoker GetInvoker(bool disableDecompression, IWebProxy? proxy)
        {
            if (disableDecompression)
            {
                if (_raw is not null) return _raw;
                lock (_createSync)
                {
                    return _raw ??= CreateInnerInvoker(proxy, DecompressionMethods.None);
                }
            }

            if (_compressed is not null) return _compressed;
            lock (_createSync)
            {
                return _compressed ??= CreateInnerInvoker(proxy, DecompressionMethods.All);
            }
        }

        public void Dispose()
        {
            _compressed?.Dispose();
            _raw?.Dispose();
        }
    }
}

/// <summary>
/// Answers requests from a folder of synthetic samples listed in its <c>fixtures.json</c>
/// (<c>{"responses":[{"prefix":"https://…","file":"…","contentType":"…"}]}</c>; the longest matching prefix wins).
/// A request without a sample fails; nothing is ever sent to the network, and the folder is only read.
/// </summary>
public sealed class OnlineFixtureHandler : HttpMessageHandler
{
    public const string ModeName = "Online test fixture mode (测试样例模式)";

    private readonly string _folder;
    private readonly Action<string>? _log;
    private readonly IReadOnlyList<Fixture> _fixtures;

    public OnlineFixtureHandler(string folder, Action<string>? log = null)
    {
        _folder = Path.GetFullPath(folder);
        _log = log;
        _fixtures = Load(_folder);
    }

    /// <summary>The requests answered or refused so far, for tests.</summary>
    public IReadOnlyCollection<string> Requests => _requests;
    private readonly List<string> _requests = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string url = request.RequestUri?.AbsoluteUri ?? string.Empty;
        lock (_requests) _requests.Add(url);
        Fixture? fixture = _fixtures.Where(item => url.StartsWith(item.Prefix, StringComparison.Ordinal))
            .OrderByDescending(item => item.Prefix.Length).FirstOrDefault();
        string? path = fixture is null ? null : Path.GetFullPath(Path.Combine(_folder, fixture.File));
        if (fixture is null || path is null || !IsInside(path, _folder) || !File.Exists(path))
        {
            _log?.Invoke($"{ModeName}: no sample for {url}; the request fails and is not sent.");
            throw new HttpRequestException($"{ModeName}: no sample for {url}");
        }

        byte[] body = await File.ReadAllBytesAsync(path, cancellationToken);
        var response = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new ByteArrayContent(body) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue(fixture.ContentType ?? GuessType(path));
        return response;
    }

    private static string GuessType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".json" => "application/json",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".zip" => "application/zip",
        _ => "application/octet-stream"
    };

    private static bool IsInside(string path, string folder)
        => path.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<Fixture> Load(string folder)
    {
        string index = Path.Combine(folder, "fixtures.json");
        if (!File.Exists(index)) return [];
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(index));
        if (!document.RootElement.TryGetProperty("responses", out JsonElement responses) || responses.ValueKind != JsonValueKind.Array) return [];
        return responses.EnumerateArray()
            .Select(item => new Fixture(
                item.TryGetProperty("prefix", out JsonElement prefix) ? prefix.GetString() ?? string.Empty : string.Empty,
                item.TryGetProperty("file", out JsonElement file) ? file.GetString() ?? string.Empty : string.Empty,
                item.TryGetProperty("contentType", out JsonElement type) ? type.GetString() : null))
            .Where(item => item.Prefix.Length > 0 && item.File.Length > 0)
            .ToArray();
    }

    private sealed record Fixture(string Prefix, string File, string? ContentType);
}

using System.Net;
using System.Net.Sockets;
using System.Text;
using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests;

// Issue #169: the system proxy as before, a manual proxy, or none, switched on the app's one HTTP client.
public sealed class NetworkProxyTests
{
    [Theory]
    [InlineData("127.0.0.1:8080", "http://127.0.0.1:8080")]
    [InlineData(" http://proxy.example:3128/ ", "http://proxy.example:3128")]
    [InlineData("HTTP://Proxy.Example:3128", "http://proxy.example:3128")]
    [InlineData("socks5://127.0.0.1:1080", "socks5://127.0.0.1:1080")]
    [InlineData("http://[::1]:8080", "http://[::1]:8080")]
    public void TryParseAddress_AcceptsHttpAndSocks5WithAPort(string typed, string saved)
    {
        Assert.True(NetworkProxySettings.TryParseAddress(typed, out Uri? address));
        Assert.Equal(saved, NetworkProxySettings.FormatAddress(address!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("127.0.0.1")]
    [InlineData("http://127.0.0.1")]
    [InlineData("http://127.0.0.1:0")]
    [InlineData("http://127.0.0.1:70000")]
    [InlineData("https://127.0.0.1:8080")]
    [InlineData("ftp://127.0.0.1:21")]
    [InlineData("socks4://127.0.0.1:1080")]
    [InlineData("http://user:secret@127.0.0.1:8080")]
    [InlineData("http://127.0.0.1:8080/path")]
    [InlineData("http://proxy example:8080")]
    public void TryParseAddress_RefusesOtherAddresses(string? typed)
    {
        Assert.False(NetworkProxySettings.TryParseAddress(typed, out Uri? address));
        Assert.Null(address);
    }

    [Theory]
    [InlineData(null, NetworkProxyMode.System)]
    [InlineData("", NetworkProxyMode.System)]
    [InlineData("system", NetworkProxyMode.System)]
    [InlineData("Manual", NetworkProxyMode.Manual)]
    [InlineData("none", NetworkProxyMode.None)]
    [InlineData("later-version", NetworkProxyMode.System)]
    public void Mode_IsReadFromItsWord(string? saved, NetworkProxyMode mode)
    {
        Assert.Equal(mode, NetworkProxySettings.ParseMode(saved));
        if (saved is "system" or "none") Assert.Equal(saved, NetworkProxySettings.FormatMode(mode));
    }

    [Fact]
    public void Effective_UsesTheSystemProxyUntilAManualAddressIsValid()
    {
        Assert.Equal((NetworkProxyMode.System, (Uri?)null), NetworkProxySettings.Effective(NetworkProxyMode.Manual, null));
        Assert.Equal((NetworkProxyMode.System, (Uri?)null), NetworkProxySettings.Effective(NetworkProxyMode.Manual, "nonsense"));
        Assert.Equal((NetworkProxyMode.None, (Uri?)null), NetworkProxySettings.Effective(NetworkProxyMode.None, "127.0.0.1:8080"));
        (NetworkProxyMode mode, Uri? address) = NetworkProxySettings.Effective(NetworkProxyMode.Manual, "127.0.0.1:8080");
        Assert.Equal(NetworkProxyMode.Manual, mode);
        Assert.Equal("http://127.0.0.1:8080", NetworkProxySettings.FormatAddress(address!));
    }

    [Fact]
    public void BrowserArguments_FollowTheSetting()
    {
        NetworkProxySettings.TryParseAddress("socks5://127.0.0.1:1080", out Uri? address);
        Assert.Equal("--proxy-server=socks5://127.0.0.1:1080", NetworkProxySettings.BrowserArguments(NetworkProxyMode.Manual, address));
        Assert.Equal("--no-proxy-server", NetworkProxySettings.BrowserArguments(NetworkProxyMode.None, null));
        Assert.Null(NetworkProxySettings.BrowserArguments(NetworkProxyMode.System, null));
    }

    private sealed class FixedProxy(Uri address) : IWebProxy
    {
        public ICredentials? Credentials { get; set; } = new NetworkCredential("system", "proxy");
        public Uri? GetProxy(Uri destination) => address;
        public bool IsBypassed(Uri host) => host.Host == "bypassed.example";
    }

    [Fact]
    public void SwitchableProxy_AsksTheCurrentSetting()
    {
        var system = new FixedProxy(new Uri("http://system.example:8080"));
        var proxy = new SwitchableWebProxy(() => system);
        var site = new Uri("https://gamebanana.com/");

        // As before: the system proxy decides.
        Assert.Equal(NetworkProxyMode.System, proxy.Mode);
        Assert.Equal(system.GetProxy(site), proxy.GetProxy(site));
        Assert.True(proxy.IsBypassed(new Uri("https://bypassed.example/")));
        Assert.Same(system.Credentials, proxy.Credentials);

        NetworkProxySettings.TryParseAddress("127.0.0.1:8080", out Uri? manual);
        proxy.Configure(NetworkProxyMode.Manual, manual);
        Assert.Equal(manual, proxy.GetProxy(site));
        Assert.False(proxy.IsBypassed(site));
        Assert.True(proxy.IsBypassed(new Uri("http://127.0.0.1:5000/")));
        Assert.Null(proxy.Credentials);

        proxy.Configure(NetworkProxyMode.None, manual);
        Assert.True(proxy.IsBypassed(site));
        Assert.Null(proxy.GetProxy(site));
        Assert.Null(proxy.Address);

        Assert.Throws<ArgumentNullException>(() => proxy.Configure(NetworkProxyMode.Manual, null));
    }

    // A one-request-per-connection HTTP proxy on a loopback port that answers every request itself.
    private sealed class FakeHttpProxy : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        public FakeHttpProxy()
        {
            _listener.Start();
            _loop = Task.Run(ServeAsync);
        }

        public List<string> RequestLines { get; } = [];

        public Uri Address => new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}");

        private async Task ServeAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
                catch (OperationCanceledException) { return; }
                catch (SocketException) { return; }
                using (client)
                {
                    NetworkStream stream = client.GetStream();
                    var request = new StringBuilder();
                    var buffer = new byte[4096];
                    while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                    {
                        int read = await stream.ReadAsync(buffer);
                        if (read == 0) break;
                        request.Append(Encoding.ASCII.GetString(buffer, 0, read));
                    }
                    lock (RequestLines) RequestLines.Add(request.ToString().Split("\r\n")[0]);
                    byte[] response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 7\r\nConnection: close\r\n\r\nproxied");
                    await stream.WriteAsync(response);
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            _listener.Stop();
            try { await _loop; } catch (Exception) { }
            _stop.Dispose();
        }
    }

    // The app's client with the switchable proxy: a manual proxy carries the request, and switching to no proxy applies
    // to the next request on the same client. The site name can only be reached through the proxy (.invalid never
    // resolves), so nothing here goes to the network.
    [Fact]
    public async Task TheAppClient_GoesThroughTheManualProxyAndSwitchesOnTheNextRequest()
    {
        await using var fake = new FakeHttpProxy();
        var proxy = new SwitchableWebProxy(() => null);
        using HttpClient client = OnlineHttpClientFactory.Create("IntegratedModManager/test", fixturesFolder: null, proxy: proxy);
        client.Timeout = TimeSpan.FromSeconds(20);

        proxy.Configure(NetworkProxyMode.Manual, fake.Address);
        Assert.Equal("proxied", await client.GetStringAsync("http://imm-proxy-test.invalid/ping"));
        Assert.Equal("GET http://imm-proxy-test.invalid/ping HTTP/1.1", Assert.Single(fake.RequestLines));

        proxy.Configure(NetworkProxyMode.None, null);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetStringAsync("http://imm-proxy-test.invalid/ping"));
        Assert.Single(fake.RequestLines);
    }

    [Fact]
    public async Task TheAppClient_NegotiatesCompressionAndDropsPooledKeepAliveConnectionsOnProxyChange()
    {
        await using var keepAliveProxy = new KeepAliveGzipProxy();
        var proxy = new SwitchableWebProxy(() => null);
        int changes = 0;
        proxy.Changed += () => changes++;

        using HttpClient client = OnlineHttpClientFactory.Create("IntegratedModManager/test", fixturesFolder: null, proxy: proxy);
        client.Timeout = TimeSpan.FromSeconds(20);

        proxy.Configure(NetworkProxyMode.Manual, keepAliveProxy.Address);
        proxy.Configure(NetworkProxyMode.Manual, keepAliveProxy.Address); // No-op does not fire Changed again.
        Assert.Equal(1, changes);

        string body = await client.GetStringAsync("http://imm-proxy-test.invalid/compressed");
        Assert.Equal("compressed-payload", body);
        Assert.Contains("gzip", keepAliveProxy.LastAcceptEncoding ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        // Archive downloads opt out of automatic decompression so .tar.gz responses keep their raw gzip bytes.
        using var rawRequest = new HttpRequestMessage(HttpMethod.Get, "http://imm-proxy-test.invalid/archive.tar.gz");
        rawRequest.Options.Set(OnlineHttpClientFactory.DisableAutomaticDecompressionOption, true);
        using HttpResponseMessage rawResponse = await client.SendAsync(rawRequest);
        byte[] rawBytes = await rawResponse.Content.ReadAsByteArrayAsync();
        Assert.True(rawBytes.Length >= 2 && rawBytes[0] == 0x1F && rawBytes[1] == 0x8B);

        // Switching to None must rotate the underlying SocketsHttpHandler so the idle keep-alive proxy socket is not reused.
        proxy.Configure(NetworkProxyMode.None, null);
        Assert.Equal(2, changes);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetStringAsync("http://imm-proxy-test.invalid/compressed"));
        Assert.Equal(2, keepAliveProxy.RequestCount);
    }

    [Fact]
    public async Task TheAppClient_RotatesIsolatedConnectionPoolAfterHttp429WithoutDisturbingMainPool()
    {
        await using var keepAliveProxy = new KeepAliveGzipProxy();
        var proxy = new SwitchableWebProxy(() => null);
        using HttpClient client = OnlineHttpClientFactory.Create("IntegratedModManager/test", fixturesFolder: null, proxy: proxy);
        client.Timeout = TimeSpan.FromSeconds(20);
        proxy.Configure(NetworkProxyMode.Manual, keepAliveProxy.Address);

        // Main pool opens connection #1.
        Assert.Equal("compressed-payload", await client.GetStringAsync("http://imm-proxy-test.invalid/compressed"));
        Assert.Equal(1, keepAliveProxy.AcceptedConnections);

        // Rate-limit-sensitive requests share isolated connection #2 while healthy.
        for (int i = 0; i < 2; i++)
        {
            using var okRequest = new HttpRequestMessage(HttpMethod.Get, "http://imm-proxy-test.invalid/compressed");
            okRequest.Options.Set(OnlineHttpClientFactory.RotateConnectionOnRateLimitOption, true);
            using HttpResponseMessage okResponse = await client.SendAsync(okRequest);
            Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);
        }

        Assert.Equal(2, keepAliveProxy.AcceptedConnections);

        // An HTTP 429 response retires the isolated pool so the next request opens connection #3.
        using (var rateLimitedRequest = new HttpRequestMessage(HttpMethod.Get, "http://imm-proxy-test.invalid/rate-limit"))
        {
            rateLimitedRequest.Options.Set(OnlineHttpClientFactory.RotateConnectionOnRateLimitOption, true);
            using HttpResponseMessage rateLimitedResponse = await client.SendAsync(rateLimitedRequest);
            Assert.Equal(HttpStatusCode.TooManyRequests, rateLimitedResponse.StatusCode);
        }

        using (var freshRequest = new HttpRequestMessage(HttpMethod.Get, "http://imm-proxy-test.invalid/compressed"))
        {
            freshRequest.Options.Set(OnlineHttpClientFactory.RotateConnectionOnRateLimitOption, true);
            using HttpResponseMessage freshResponse = await client.SendAsync(freshRequest);
            Assert.Equal(HttpStatusCode.OK, freshResponse.StatusCode);
        }

        Assert.Equal(3, keepAliveProxy.AcceptedConnections);

        // Main pool connection #1 remains untouched and reused.
        Assert.Equal("compressed-payload", await client.GetStringAsync("http://imm-proxy-test.invalid/compressed"));
        Assert.Equal(3, keepAliveProxy.AcceptedConnections);
    }

    // A proxy change retires the connection pool as soon as no request is waiting for headers, but an archive download
    // is still reading its body then. Retiring must only stop reuse: the body that is already arriving has to finish.
    [Fact]
    public async Task TheAppClient_FinishesAResponseBodyThatIsArrivingWhenTheProxyChanges()
    {
        await using var slowProxy = new SlowBodyProxy();
        var proxy = new SwitchableWebProxy(() => null);
        using HttpClient client = OnlineHttpClientFactory.Create("IntegratedModManager/test", fixturesFolder: null, proxy: proxy);
        client.Timeout = TimeSpan.FromSeconds(20);
        proxy.Configure(NetworkProxyMode.Manual, slowProxy.Address);

        using var request = new HttpRequestMessage(HttpMethod.Get, "http://imm-proxy-test.invalid/archive.zip");
        request.Options.Set(OnlineHttpClientFactory.DisableAutomaticDecompressionOption, true);
        using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        await using Stream body = await response.Content.ReadAsStreamAsync();
        var received = new MemoryStream();
        var buffer = new byte[SlowBodyProxy.PartLength];
        int first = 0;
        while (first < SlowBodyProxy.PartLength)
        {
            int read = await body.ReadAsync(buffer.AsMemory(first));
            Assert.NotEqual(0, read);
            first += read;
        }

        received.Write(buffer, 0, first);
        proxy.Configure(NetworkProxyMode.None, null);
        await Task.Delay(200);
        slowProxy.SendTheRest();
        await body.CopyToAsync(received);

        Assert.Equal(SlowBodyProxy.Body, received.ToArray());
    }

    // Sends the headers and the first half of a body, then the second half only when the test asks for it.
    private sealed class SlowBodyProxy : IAsyncDisposable
    {
        public const int PartLength = 64 * 1024;
        public static readonly byte[] Body = Enumerable.Range(0, PartLength * 2).Select(index => (byte)(index * 7)).ToArray();

        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly TaskCompletionSource _rest = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        public SlowBodyProxy()
        {
            _listener.Start();
            _loop = Task.Run(ServeAsync);
        }

        public Uri Address => new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}");

        public void SendTheRest() => _rest.TrySetResult();

        private async Task ServeAsync()
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (OperationCanceledException) { return; }
            catch (SocketException) { return; }
            using (client)
            {
                NetworkStream stream = client.GetStream();
                var request = new StringBuilder();
                var buffer = new byte[4096];
                while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    int read = await stream.ReadAsync(buffer, _stop.Token);
                    if (read == 0) return;
                    request.Append(Encoding.ASCII.GetString(buffer, 0, read));
                }

                byte[] headers = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: application/zip\r\nContent-Length: {Body.Length}\r\nConnection: keep-alive\r\n\r\n");
                await stream.WriteAsync(headers, _stop.Token);
                await stream.WriteAsync(Body.AsMemory(0, PartLength), _stop.Token);
                await stream.FlushAsync(_stop.Token);
                await _rest.Task.WaitAsync(_stop.Token);
                await stream.WriteAsync(Body.AsMemory(PartLength), _stop.Token);
                await stream.FlushAsync(_stop.Token);
                try { await Task.Delay(Timeout.Infinite, _stop.Token); }
                catch (OperationCanceledException) { }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            _listener.Stop();
            try { await _loop; } catch (Exception) { }
            _stop.Dispose();
        }
    }

    private sealed class KeepAliveGzipProxy : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        public KeepAliveGzipProxy()
        {
            _listener.Start();
            _loop = Task.Run(ServeAsync);
        }

        public Uri Address => new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}");
        public int AcceptedConnections => Volatile.Read(ref _acceptedConnections);
        public int RequestCount { get; private set; }
        public string? LastAcceptEncoding { get; private set; }
        private int _acceptedConnections;

        private async Task ServeAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
                catch (OperationCanceledException) { return; }
                catch (SocketException) { return; }

                Interlocked.Increment(ref _acceptedConnections);
                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        NetworkStream stream = client.GetStream();
                        var buffer = new byte[4096];
                        while (!_stop.IsCancellationRequested)
                        {
                            var request = new StringBuilder();
                            while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                            {
                                int read;
                                try { read = await stream.ReadAsync(buffer, _stop.Token); }
                                catch { return; }
                                if (read == 0) return;
                                request.Append(Encoding.ASCII.GetString(buffer, 0, read));
                            }

                            RequestCount++;
                            string requestText = request.ToString();
                            string requestLine = requestText.Split("\r\n")[0];
                            foreach (string line in requestText.Split("\r\n"))
                            {
                                if (line.StartsWith("Accept-Encoding:", StringComparison.OrdinalIgnoreCase))
                                {
                                    LastAcceptEncoding = line["Accept-Encoding:".Length..].Trim();
                                }
                            }

                            if (requestLine.Contains("/rate-limit", StringComparison.OrdinalIgnoreCase))
                            {
                                byte[] rateLimited = Encoding.ASCII.GetBytes(
                                    "HTTP/1.1 429 Too Many Requests\r\nContent-Length: 0\r\nConnection: keep-alive\r\n\r\n");
                                await stream.WriteAsync(rateLimited, _stop.Token);
                                continue;
                            }

                            byte[] gzPayload;
                            using (var ms = new MemoryStream())
                            {
                                using (var gzip = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Compress, leaveOpen: true))
                                {
                                    byte[] raw = Encoding.UTF8.GetBytes("compressed-payload");
                                    gzip.Write(raw, 0, raw.Length);
                                }
                                gzPayload = ms.ToArray();
                            }

                            byte[] headers = Encoding.ASCII.GetBytes(
                                $"HTTP/1.1 200 OK\r\nContent-Encoding: gzip\r\nContent-Length: {gzPayload.Length}\r\nConnection: keep-alive\r\n\r\n");
                            await stream.WriteAsync(headers, _stop.Token);
                            await stream.WriteAsync(gzPayload, _stop.Token);
                        }
                    }
                });
            }
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            _listener.Stop();
            try { await _loop; } catch (Exception) { }
            _stop.Dispose();
        }
    }

    [Fact]
    public async Task Reachability_CountsAnyAnswerAndReportsAFailure()
    {
        await using var fake = new FakeHttpProxy();
        var proxy = new SwitchableWebProxy(() => null);
        using HttpClient client = OnlineHttpClientFactory.Create("IntegratedModManager/test", fixturesFolder: null, proxy: proxy);

        proxy.Configure(NetworkProxyMode.Manual, fake.Address);
        NetworkCheckResult reached = await NetworkReachability.CheckAsync(client, new Uri("http://imm-proxy-test.invalid/"), TimeSpan.FromSeconds(20));
        Assert.True(reached.Reached);
        Assert.Equal(200, reached.Status);
        Assert.StartsWith("HEAD http://imm-proxy-test.invalid/", Assert.Single(fake.RequestLines));

        proxy.Configure(NetworkProxyMode.None, null);
        NetworkCheckResult failed = await NetworkReachability.CheckAsync(client, new Uri("http://imm-proxy-test.invalid/"), TimeSpan.FromSeconds(20));
        Assert.False(failed.Reached);
        Assert.False(failed.TimedOut);
        Assert.False(string.IsNullOrWhiteSpace(failed.Error));
    }

    [Fact]
    public void Reachability_ChecksTheThreeSitesTheAppUses()
        => Assert.Equal(["github", "gamebanana", "endfield"], NetworkReachability.Sites.Select(site => site.Id));
}

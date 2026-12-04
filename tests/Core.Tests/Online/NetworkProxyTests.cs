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

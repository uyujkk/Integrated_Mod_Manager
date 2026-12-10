using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;

namespace IntegratedModManager.Core.Online;

/// <summary>How the app reaches the network (issue #169).</summary>
public enum NetworkProxyMode
{
    /// <summary>Through the proxy set in Windows, as before the setting existed.</summary>
    System,

    /// <summary>Through the proxy address the user saved.</summary>
    Manual,

    /// <summary>Directly, whatever Windows is set to.</summary>
    None
}

/// <summary>
/// The proxy setting as saved and as used: the mode's word in beta-shell.json, the address the user types, and what the
/// app actually uses. A manual proxy needs a saved address; until there is one, the system proxy is used.
/// </summary>
public static partial class NetworkProxySettings
{
    /// <summary>The schemes a proxy address may have: what the HTTP client and the GameBanana page both understand.</summary>
    public static readonly IReadOnlyList<string> Schemes = ["http", "socks5"];

    public static NetworkProxyMode ParseMode(string? saved) => saved?.Trim().ToLowerInvariant() switch
    {
        "manual" => NetworkProxyMode.Manual,
        "none" => NetworkProxyMode.None,
        _ => NetworkProxyMode.System
    };

    public static string FormatMode(NetworkProxyMode mode) => mode switch
    {
        NetworkProxyMode.Manual => "manual",
        NetworkProxyMode.None => "none",
        _ => "system"
    };

    // scheme://, then the host (a name, an IPv4 address or a bracketed IPv6 address), then the port.
    [GeneratedRegex(@"^(?<scheme>[A-Za-z][A-Za-z0-9+.-]*)://(?<host>\[[0-9A-Fa-f:.]+\]|[^/:@\[\]\s]+):(?<port>\d{1,5})/?$")]
    private static partial Regex AddressPattern();

    /// <summary>
    /// Reads a typed proxy address: <c>host:port</c> (taken as HTTP), <c>http://host:port</c> or <c>socks5://host:port</c>.
    /// The port is required. A user name and password are not supported, so an address with them is refused rather
    /// than saved in plain text.
    /// </summary>
    public static bool TryParseAddress(string? text, out Uri? address)
    {
        address = null;
        string value = text?.Trim() ?? string.Empty;
        if (value.Length == 0) return false;
        if (!value.Contains("://", StringComparison.Ordinal)) value = "http://" + value;
        Match match = AddressPattern().Match(value);
        if (!match.Success) return false;
        string scheme = match.Groups["scheme"].Value.ToLowerInvariant();
        if (!Schemes.Contains(scheme)) return false;
        if (!int.TryParse(match.Groups["port"].Value, out int port) || port is < 1 or > 65535) return false;
        if (!Uri.TryCreate($"{scheme}://{match.Groups["host"].Value}:{port}/", UriKind.Absolute, out Uri? parsed)
            || parsed.HostNameType == UriHostNameType.Unknown)
            return false;
        address = parsed;
        return true;
    }

    /// <summary>The address as it is saved and shown: <c>scheme://host:port</c>.</summary>
    public static string FormatAddress(Uri address) => $"{address.Scheme}://{address.Host}:{address.Port}";

    /// <summary>What the app uses: a manual proxy without a valid saved address falls back to the system proxy.</summary>
    public static (NetworkProxyMode Mode, Uri? Address) Effective(NetworkProxyMode mode, string? savedAddress)
    {
        if (mode != NetworkProxyMode.Manual) return (mode, null);
        return TryParseAddress(savedAddress, out Uri? address) ? (NetworkProxyMode.Manual, address) : (NetworkProxyMode.System, null);
    }

    /// <summary>
    /// The arguments for the GameBanana page's browser (WebView2): the manual proxy or no proxy; null keeps the
    /// system proxy, which the browser follows by itself. Local addresses never go through the proxy. A parsed address
    /// has no spaces or quotes, so it needs no quoting.
    /// </summary>
    public static string? BrowserArguments(NetworkProxyMode mode, Uri? address) => mode switch
    {
        NetworkProxyMode.Manual when address is not null => $"--proxy-server={FormatAddress(address)}",
        NetworkProxyMode.None => "--no-proxy-server",
        _ => null
    };
}

/// <summary>
/// The proxy of the app's one HTTP client (issue #169). It asks the current setting on every request, so a change
/// applies to the next request without making a new client. The system mode hands the request to the proxy Windows
/// is set to, as the client did before; local addresses never go through a manual proxy.
/// </summary>
public sealed class SwitchableWebProxy : IWebProxy
{
    private readonly Func<IWebProxy?> _system;
    private volatile Setting _setting = new(NetworkProxyMode.System, null);

    private sealed record Setting(NetworkProxyMode Mode, Uri? Address);

    /// <param name="system">The system proxy; by default the one .NET reads from the Windows settings.</param>
    public SwitchableWebProxy(Func<IWebProxy?>? system = null) => _system = system ?? (() => HttpClient.DefaultProxy);

    public NetworkProxyMode Mode => _setting.Mode;

    public Uri? Address => _setting.Address;

    /// <summary>Raised when the active proxy mode or address changes so pooled connections can be refreshed.</summary>
    public event Action? Changed;

    /// <summary>Uses <paramref name="mode"/> from the next request; a manual proxy needs its address.</summary>
    public void Configure(NetworkProxyMode mode, Uri? address)
    {
        if (mode == NetworkProxyMode.Manual && address is null)
            throw new ArgumentNullException(nameof(address), "A manual proxy needs an address.");
        var next = new Setting(mode, mode == NetworkProxyMode.Manual ? address : null);
        if (next == _setting)
        {
            return;
        }

        _setting = next;
        Changed?.Invoke();
    }

    /// <summary>The system proxy's credentials in the system mode (as before); none for a manual proxy.</summary>
    public ICredentials? Credentials
    {
        get => _setting.Mode == NetworkProxyMode.System ? _system()?.Credentials : null;
        set { }
    }

    public Uri? GetProxy(Uri destination)
    {
        Setting setting = _setting;
        return setting.Mode switch
        {
            NetworkProxyMode.Manual => setting.Address,
            NetworkProxyMode.System => _system()?.GetProxy(destination),
            _ => null
        };
    }

    public bool IsBypassed(Uri host)
    {
        Setting setting = _setting;
        return setting.Mode switch
        {
            NetworkProxyMode.None => true,
            NetworkProxyMode.Manual => host.IsLoopback,
            _ => _system()?.IsBypassed(host) ?? true
        };
    }
}

/// <summary>Whether a site answers through the current proxy setting (Settings › Network › Test connection).</summary>
public static class NetworkReachability
{
    /// <summary>
    /// The sites the app talks to, in the order the test lists them: app updates, the Online page, the Endfield
    /// character list. The page names them in the current language by id.
    /// </summary>
    public static readonly IReadOnlyList<(string Id, Uri Address)> Sites =
    [
        ("github", new Uri("https://api.github.com/")),
        ("gamebanana", new Uri("https://gamebanana.com/")),
        ("endfield", new Uri(CharacterCatalogClient.EndfieldOperatorCatalogUrl))
    ];

    /// <summary>
    /// Asks <paramref name="address"/> for its headers. Any answer counts as reached, an error status included: the
    /// test is about the way there, not about the page.
    /// </summary>
    public static async Task<NetworkCheckResult> CheckAsync(HttpClient client, Uri address, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, address);
            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token);
            return new NetworkCheckResult(true, watch.Elapsed, (int)response.StatusCode, null, false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new NetworkCheckResult(false, watch.Elapsed, null, null, true);
        }
        catch (HttpRequestException ex)
        {
            return new NetworkCheckResult(false, watch.Elapsed, null, ex.InnerException?.Message ?? ex.Message, false);
        }
    }
}

/// <param name="Reached">An answer came back.</param>
/// <param name="Status">The HTTP status of that answer.</param>
/// <param name="Error">Why there was no answer, when the request failed.</param>
/// <param name="TimedOut">No answer within the time allowed.</param>
public sealed record NetworkCheckResult(bool Reached, TimeSpan Elapsed, int? Status, string? Error, bool TimedOut);

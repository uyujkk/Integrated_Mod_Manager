using System.Globalization;
using IntegratedModManager.Core.Online;

namespace ModFolderCopier.WinUI;

// Issue #169: Settings › Network. The app's one HTTP client asks NetworkProxy on every request (MainWindow.OnlineHost.cs),
// so a saved change applies to the next request; the GameBanana page reads the same setting each time it opens.
public sealed partial class MainWindow
{
    /// <summary>The proxy of the window's HTTP client: the system proxy until the settings are read.</summary>
    internal static readonly SwitchableWebProxy NetworkProxy = new();

    private static readonly TimeSpan NetworkTestTimeout = TimeSpan.FromSeconds(15);

    private bool _isApplyingNetworkSetting;
    private bool _isTestingNetwork;

    // The saved setting to the client, and to the page's choices.
    private void ApplyNetworkProxySetting()
    {
        (NetworkProxyMode mode, Uri? address) = NetworkProxySettings.Effective(_shell.NetworkProxy, _shell.NetworkProxyAddress);
        NetworkProxy.Configure(mode, address);
        _isApplyingNetworkSetting = true;
        SettingsView.ProxyModeIndex = (int)_shell.NetworkProxy;
        SettingsView.ProxyAddress = _shell.NetworkProxyAddress ?? string.Empty;
        _isApplyingNetworkSetting = false;
    }

    private void OnProxyModeChosen()
    {
        if (_isApplyingNetworkSetting) return;
        var mode = (NetworkProxyMode)SettingsView.ProxyModeIndex;
        if (mode == _shell.NetworkProxy) return;
        _shell.NetworkProxy = mode;
        ApplyNetworkProxySetting();
        SaveShellConfig();
        SettingsView.NetworkStatus = mode == NetworkProxyMode.Manual && NetworkProxy.Mode != NetworkProxyMode.Manual
            ? T("Settings.NetworkEnterAddress")
            : NetworkInUseText();
    }

    private void SaveProxyAddress()
    {
        if (!NetworkProxySettings.TryParseAddress(SettingsView.ProxyAddress, out Uri? address))
        {
            SettingsView.NetworkStatus = T("Settings.NetworkAddressInvalid");
            return;
        }

        _shell.NetworkProxyAddress = NetworkProxySettings.FormatAddress(address!);
        ApplyNetworkProxySetting();
        SaveShellConfig();
        SettingsView.NetworkStatus = _shell.NetworkProxy == NetworkProxyMode.Manual ? NetworkInUseText() : T("Settings.NetworkAddressSaved");
    }

    private string NetworkInUseText() => NetworkProxy.Mode switch
    {
        NetworkProxyMode.Manual => T("Settings.NetworkUsingProxy", NetworkProxySettings.FormatAddress(NetworkProxy.Address!)),
        NetworkProxyMode.None => T("Settings.NetworkUsingNoProxy"),
        _ => T("Settings.NetworkUsingSystemProxy")
    };

    // Asks each site the app talks to for its headers, all at once, with the setting in use now.
    private async void TestNetworkConnection() => await RunUiActionAsync("Test network connection", async () =>
    {
        if (_isTestingNetwork) return;
        _isTestingNetwork = true;
        SettingsView.IsTestingNetwork = true;
        SettingsView.NetworkStatus = T("Settings.NetworkTesting");
        try
        {
            string heading = NetworkProxy.Mode switch
            {
                NetworkProxyMode.Manual => T("Settings.NetworkTestedThroughProxy", NetworkProxySettings.FormatAddress(NetworkProxy.Address!)),
                NetworkProxyMode.None => T("Settings.NetworkTestedWithoutProxy"),
                _ => T("Settings.NetworkTestedWithSystemProxy")
            };
            NetworkCheckResult[] results = await Task.WhenAll(NetworkReachability.Sites.Select(site =>
                NetworkReachability.CheckAsync(_httpClient, site.Address, NetworkTestTimeout)));
            IEnumerable<string> lines = NetworkReachability.Sites.Zip(results, (site, result) => FormatNetworkCheck(NetworkSiteName(site.Id), result));
            SettingsView.NetworkStatus = heading + Environment.NewLine + string.Join(Environment.NewLine, lines);
        }
        finally
        {
            _isTestingNetwork = false;
            SettingsView.IsTestingNetwork = false;
        }
    });

    private string NetworkSiteName(string id) => id switch
    {
        "github" => "GitHub",
        "gamebanana" => "GameBanana",
        _ => T("Settings.NetworkSiteEndfield")
    };

    private string FormatNetworkCheck(string site, NetworkCheckResult result)
    {
        if (result.Reached && result.Status == 407) return T("Settings.NetworkCheckProxyAuth", site);
        if (result.Reached) return T("Settings.NetworkCheckOk", site, result.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture));
        if (result.TimedOut) return T("Settings.NetworkCheckTimedOut", site, (int)NetworkTestTimeout.TotalSeconds);
        return T("Settings.NetworkCheckFailed", site, result.Error ?? string.Empty);
    }
}

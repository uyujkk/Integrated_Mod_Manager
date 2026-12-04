using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;

namespace IntegratedModManager.UI.Tests;

// Issue #169: Settings › Network. The proxy choice and its address are saved; a wrong address is refused and not saved.
public sealed class NetworkSettingsTests
{
    [Fact]
    public void Settings_ProxyAddressIsCheckedAndSaved()
    {
        using AppSession app = AppSession.Configured((shell, _) => shell["CurrentPrimarySection"] = "settings").Start();
        app.Resize(1700, 1000);

        // The system proxy by default: no address to type.
        AutomationElement choice = app.Find("NetworkProxyComboBox", TimeSpan.FromSeconds(10));
        choice.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
        Assert.False(app.Shows("NetworkProxyAddressTextBox"));

        choice.AsComboBox().Select(1);
        app.WaitForSaved(saved => (string?)saved["NetworkProxy"] == "manual", "The manual proxy should be saved");
        AutomationElement address = app.Find("NetworkProxyAddressTextBox", TimeSpan.FromSeconds(5));

        address.Patterns.Value.Pattern.SetValue("ftp://127.0.0.1:21");
        AppSession.Invoke(app.Find("SaveNetworkProxyButton"));
        app.FindByName(app.Text("Settings.NetworkAddressInvalid"), TimeSpan.FromSeconds(5));
        Assert.Null((string?)app.ReadSaved()["NetworkProxyAddress"]);

        // Typed without a scheme, saved as HTTP. Port 9 refuses connections, so nothing goes through it.
        address.Patterns.Value.Pattern.SetValue("127.0.0.1:9");
        AppSession.Invoke(app.Find("SaveNetworkProxyButton"));
        app.WaitForSaved(saved => (string?)saved["NetworkProxyAddress"] == "http://127.0.0.1:9", "The address should be saved as http://127.0.0.1:9");
        app.FindByName(string.Format(app.Text("Settings.NetworkUsingProxy"), "http://127.0.0.1:9"), TimeSpan.FromSeconds(5));

        // Back to the system proxy: the address is kept for later and its card goes away.
        app.Find("NetworkProxyComboBox").AsComboBox().Select(0);
        JsonNode last = app.WaitForSaved(saved => (string?)saved["NetworkProxy"] == "system", "The system proxy should be saved");
        Assert.Equal("http://127.0.0.1:9", (string?)last["NetworkProxyAddress"]);
        Assert.False(app.Shows("NetworkProxyAddressTextBox"));
        app.AssertNoErrors();
    }
}

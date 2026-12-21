using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Presets;

/// <summary>What d3dx.ini says about the loader's reload key.</summary>
public enum LoaderReloadKeyStatus
{
    /// <summary>reload_config names a key the overlay can send.</summary>
    Configured,
    /// <summary>There is no d3dx.ini where the loader is expected.</summary>
    NoFile,
    /// <summary>d3dx.ini has no reload_config in [Hunting].</summary>
    NotSet,
    /// <summary>reload_config names something the overlay cannot send (a mouse button, a list, an unknown key).</summary>
    Unsupported
}

/// <summary>
/// The loader's reload_config in d3dx.ini [Hunting] (OV-20): the key the overlay sends to make the game read the Mods
/// and their values again. Only read; the overlay sends nothing unless this names one key it can send.
/// </summary>
/// <param name="Status">Whether a sendable key was found.</param>
/// <param name="Expression">The setting as written, when there is one.</param>
/// <param name="Plan">The key to send, only when <paramref name="Status"/> is Configured.</param>
public sealed record LoaderReloadKeySetting(LoaderReloadKeyStatus Status, string? Expression, ShortcutKeyPlan? Plan)
{
    /// <summary>Reads the setting from the text of d3dx.ini; null text means the file is not there.</summary>
    public static LoaderReloadKeySetting Parse(string? d3dxIni)
    {
        if (d3dxIni is null) return new(LoaderReloadKeyStatus.NoFile, null, null);
        bool inHunting = false;
        foreach (string line in d3dxIni.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith('['))
            {
                inHunting = trimmed.StartsWith("[Hunting]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            int equals = trimmed.IndexOf('=');
            if (!inHunting || trimmed.StartsWith(';') || equals < 0
                || !trimmed[..equals].Trim().Equals("reload_config", StringComparison.OrdinalIgnoreCase)) continue;
            string value = trimmed[(equals + 1)..];
            int comment = value.IndexOf(';');
            value = (comment < 0 ? value : value[..comment]).Trim();
            if (value.Length == 0) break;
            return ShortcutKeyPlan.TryCreate(value, out ShortcutKeyPlan? plan) && plan is not null
                ? new(LoaderReloadKeyStatus.Configured, value, plan)
                : new(LoaderReloadKeyStatus.Unsupported, value, null);
        }
        return new(LoaderReloadKeyStatus.NotSet, null, null);
    }

    /// <summary>Reads d3dx.ini, the file beside the loader's d3dx_user.ini.</summary>
    public static LoaderReloadKeySetting ReadBeside(string userIniPath)
    {
        string path = D3dxIniBeside(userIniPath);
        try { return Parse(File.Exists(path) ? File.ReadAllText(path) : null); }
        catch (IOException) { return Parse(null); }
        catch (UnauthorizedAccessException) { return Parse(null); }
    }

    /// <summary>Where the loader's d3dx.ini is, given its d3dx_user.ini.</summary>
    public static string D3dxIniBeside(string userIniPath) => Path.Combine(Path.GetDirectoryName(userIniPath) ?? string.Empty, "d3dx.ini");
}

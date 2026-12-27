namespace IntegratedModManager.Core.Eff;

public enum EffInstallState
{
    /// <summary>The folder is not the game's: it has no Endfield.exe.</summary>
    NoGame,

    /// <summary>The game is there, EFF is not (or not all of it).</summary>
    NotInstalled,

    /// <summary>plugin\mods is a link to a folder that is gone, as another tool leaves it behind.</summary>
    ModsLinkBroken,

    /// <summary>EFF is there without its mods folder.</summary>
    NoModsFolder,
    Ready
}

/// <summary>
/// What of EFF is in a game folder. Only looked at: nothing here is installed, changed or removed. EFF is the user's to
/// download from its own releases page and to put beside Endfield.exe.
/// </summary>
/// <param name="ModsFolder">The real folder EFF reads: where plugin\mods leads when it is a link to a folder that exists.</param>
/// <param name="BrokenLinkTarget">Where a broken link led.</param>
/// <param name="Missing">The files that belong beside the game and are not there.</param>
public sealed record EffInstallation(EffInstallState State, string GameFolder, string ModsFolder, string? BrokenLinkTarget, IReadOnlyList<string> Missing)
{
    public const string ReleasesUrl = "https://github.com/ssice-a/EFF/releases";
    public const string GameExecutable = "Endfield.exe";

    public string PluginFolder => Path.Combine(GameFolder, "plugin");

    /// <summary>EFF's own settings. The manager also names it where an EFMI repository names its d3dx_user.ini.</summary>
    public string SettingsFile => Path.Combine(PluginFolder, EffStateEngine.AnchorFileName);

    /// <summary>What lies in plugin\mods, link or not.</summary>
    public string ModsPath => Path.Combine(PluginFolder, "mods");

    /// <summary>From the game's folder, its Endfield.exe, or a folder inside it such as plugin\mods.</summary>
    public static EffInstallation Inspect(string? path)
    {
        string? game = FindGameFolder(path);
        if (game is null) return new(EffInstallState.NoGame, path?.Trim() ?? string.Empty, string.Empty, null, []);
        var found = new EffInstallation(EffInstallState.Ready, game, string.Empty, null, []);
        string dll = Path.Combine(game, "plugin", "eff.dll"), vulkan = Path.Combine(game, "vulkan-1.dll"), direct = Path.Combine(game, "d3dcompiler_47.dll");
        var missing = new List<string>();
        if (!File.Exists(dll)) missing.Add(@"plugin\eff.dll");
        if (!File.Exists(vulkan)) missing.Add("vulkan-1.dll");
        // The game brings Microsoft's own file of this name, and an update of the game puts it back over EFF's.
        if (!File.Exists(direct) || IsMicrosofts(direct)) missing.Add("d3dcompiler_47.dll");
        found = found with { Missing = missing };
        // Either of the two starts EFF: vulkan-1.dll under Vulkan, d3dcompiler_47.dll under Direct3D 11.
        if (missing.Contains(@"plugin\eff.dll") || missing.Count == 2) return found with { State = EffInstallState.NotInstalled };
        var mods = new DirectoryInfo(found.ModsPath);
        // A broken link still answers with its own attributes.
        bool isLink = mods.LinkTarget is not null;
        if (isLink)
        {
            string? target = mods.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
            return target is not null && Directory.Exists(target)
                ? found with { ModsFolder = Path.TrimEndingDirectorySeparator(target) }
                : found with { State = EffInstallState.ModsLinkBroken, BrokenLinkTarget = target ?? mods.LinkTarget };
        }
        return mods.Exists ? found with { ModsFolder = found.ModsPath } : found with { State = EffInstallState.NoModsFolder, ModsFolder = found.ModsPath };
    }

    /// <summary>Where plugin\mods leads when it is a link to a folder that is gone, whether or not EFF is there yet.</summary>
    public string? DeadLink
    {
        get
        {
            if (State == EffInstallState.NoGame || new DirectoryInfo(ModsPath) is not { LinkTarget: { } target } link) return null;
            return Directory.Exists(link.ResolveLinkTarget(returnFinalTarget: true)?.FullName) ? null : target;
        }
    }

    /// <summary>EFF is there but not for a game started with Direct3D 11, which is how EFMI needs it started.</summary>
    public bool MissesDirect3D11 => State != EffInstallState.NotInstalled && Missing.Contains("d3dcompiler_47.dll");

    private static bool IsMicrosofts(string path)
    {
        try { return System.Diagnostics.FileVersionInfo.GetVersionInfo(path).CompanyName?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) == true; }
        catch (IOException) { return false; }
    }

    public static string? FindGameFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            string? current = Path.GetFullPath(path.Trim().Trim('"'));
            if (File.Exists(current)) current = Path.GetDirectoryName(current);
            for (int up = 0; up < 4 && current is not null; up++, current = Path.GetDirectoryName(current))
                if (File.Exists(Path.Combine(current, GameExecutable))) return Path.TrimEndingDirectorySeparator(current);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>
    /// Makes the mods folder EFF is missing. Of what is there only a link that leads nowhere goes, never a folder.
    /// </summary>
    public static void MakeModsFolder(EffInstallation found)
    {
        if (found.State is not (EffInstallState.NoModsFolder or EffInstallState.ModsLinkBroken)) throw new InvalidOperationException("EFF has a mods folder, or is not there.");
        var mods = new DirectoryInfo(found.ModsPath);
        if (mods.LinkTarget is not null)
        {
            if (Directory.Exists(mods.ResolveLinkTarget(returnFinalTarget: true)?.FullName)) throw new InvalidOperationException("The link leads to a folder again.");
            // The link itself, not recursive: it fails on anything that holds files.
            Directory.Delete(found.ModsPath);
        }
        Directory.CreateDirectory(found.ModsPath);
    }

    /// <summary>
    /// EFF is loaded in the running game: it alone holds eff_log.lock open, for as long as the game runs.
    /// </summary>
    public static bool IsRunning(string settingsFile)
    {
        string path = Path.Combine(Path.GetDirectoryName(settingsFile) ?? string.Empty, "eff_log.lock");
        if (!File.Exists(path)) return false;
        try
        {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return false; }
    }
}

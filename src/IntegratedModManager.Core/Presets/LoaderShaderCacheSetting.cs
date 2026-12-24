namespace IntegratedModManager.Core.Presets;

/// <summary>
/// The loader's cache_shaders in d3dx.ini [Rendering]: whether it keeps the shaders it compiled for the Mods, beside their
/// source, instead of compiling all of them again on every reload. Only that number changes; comments, spacing and line
/// endings stay.
/// </summary>
public static class LoaderShaderCacheSetting
{
    private const string Section = "Rendering", Key = "cache_shaders";

    /// <summary>Whether they are kept, or null when the file does not say so with a 0 or a 1.</summary>
    public static bool? Read(string d3dxIni) => Find(d3dxIni) is { } value ? value.Text == "1" : null;

    /// <summary>The file with the setting changed, or null when it has no such line to change.</summary>
    public static string? Write(string d3dxIni, bool keep)
        => Find(d3dxIni) is { } value ? d3dxIni[..value.Index] + (keep ? "1" : "0") + d3dxIni[(value.Index + value.Text.Length)..] : null;

    private static LoaderIniValue? Find(string text) => LoaderIniValue.Find(text, Section, Key) is { Text: "0" or "1" } value ? value : null;
}

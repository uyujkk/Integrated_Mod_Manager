using System.Text.RegularExpressions;

namespace IntegratedModManager.Core.Eff;

/// <summary>Which of Endfield's two loaders a Mod is made for. They read different files and different folders.</summary>
public enum ModLoaderKind
{
    /// <summary>Nothing tells: an archive in an archive, a tool, a list the site does not have.</summary>
    Unknown,

    /// <summary>EFMI, the 3DMigoto family: buffers and textures replaced by hash, in the loader's Mods folder.</summary>
    Efmi,

    /// <summary>EFF (Endfield Framework): .effres resources with a mod.ini, in the game's plugin\mods folder.</summary>
    Eff,

    /// <summary>The words on its page say EFF, but its files could not be seen.</summary>
    MaybeEff,

    /// <summary>One download with both.</summary>
    Both
}

/// <summary>
/// Tells an EFF Mod from an EFMI one. The file names decide: only EFF has .effres files, only EFMI has buffers. Words on
/// the page are a hint for when the files cannot be seen, since an EFMI Mod's page may well mention EFF.
/// </summary>
public static partial class ModLoaderDetection
{
    public static ModLoaderKind OfFileNames(IEnumerable<string> names)
    {
        bool eff = false, efmi = false;
        foreach (string name in names)
        {
            string file = name.Trim().Replace('\\', '/');
            file = file[(file.LastIndexOf('/') + 1)..];
            string extension = Path.GetExtension(file).ToLowerInvariant();
            if (extension == ".effres" || file.Equals("source-inputs.bin", StringComparison.OrdinalIgnoreCase)) eff = true;
            else if (extension is ".ib" or ".buf" or ".hlsl" or ".assets" || BufferPattern().IsMatch(extension)) efmi = true;
        }
        return eff && efmi ? ModLoaderKind.Both : eff ? ModLoaderKind.Eff : efmi ? ModLoaderKind.Efmi : ModLoaderKind.Unknown;
    }

    /// <summary>The files first; the page's words only when the files say nothing.</summary>
    public static ModLoaderKind Combine(ModLoaderKind files, string? words)
        => files == ModLoaderKind.Unknown && MentionsEff(words) ? ModLoaderKind.MaybeEff : files;

    public static bool MentionsEff(string? text) => !string.IsNullOrEmpty(text) && EffWordPattern().IsMatch(text) && !EfmiOnlyPattern().IsMatch(text);

    /// <summary>A Mod folder on the disk: an EFF mod.ini anywhere in it decides, then the file names.</summary>
    public static ModLoaderKind OfFolder(string folder, int maximumFiles = 4000)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return ModLoaderKind.Unknown;
        IEnumerable<string> names = Directory.EnumerateFiles(folder, "*", new EnumerationOptions
            { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Take(maximumFiles);
        ModLoaderKind files = OfFileNames(names);
        if (files is ModLoaderKind.Eff or ModLoaderKind.Both) return files;
        if (EffModManifest.FindRoots(folder).Count > 0) return files == ModLoaderKind.Efmi ? ModLoaderKind.Both : ModLoaderKind.Eff;
        return files;
    }

    /// <summary>Whether a Mod can go into a repository of that loader. What is not known is let through: the user may know.</summary>
    public static bool Fits(ModLoaderKind mod, bool effRepository)
        => mod switch { ModLoaderKind.Eff => effRepository, ModLoaderKind.Efmi => !effRepository, _ => true };

    [GeneratedRegex(@"^\.vb\d*$", RegexOptions.CultureInvariant)]
    private static partial Regex BufferPattern();

    [GeneratedRegex(@"(?<![A-Za-z])EFF(?![A-Za-z])|Endfield\s+Framework", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EffWordPattern();

    [GeneratedRegex(@"EFMI\s*(version|版)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EfmiOnlyPattern();
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntegratedModManager.Core.Presets;

/// <summary>One outfit as a file: which Mods it has, by path, and optionally their values; never the Mods themselves.</summary>
public sealed record OutfitShareFile([property: JsonRequired] string Format, [property: JsonRequired] int Version,
    [property: JsonRequired] string Name, [property: JsonRequired] string Character, [property: JsonRequired] string Game,
    [property: JsonRequired] bool IncludesPersistentState, [property: JsonRequired] IReadOnlyList<PresetShareMod> Mods);

/// <summary>What an outfit file becomes for a character of this repository.</summary>
/// <param name="Mods">All of its Mods, those of its own character moved to the chosen one's folder.</param>
/// <param name="Missing">Paths this repository does not have now.</param>
/// <param name="SameGame">Both games are known to be the same, or one is unknown.</param>
public sealed record OutfitSharePreview(IReadOnlyList<PresetShareMod> Mods, IReadOnlyList<string> Missing, bool SameGame);

/// <summary>The file was written by a newer version of the app, whose outfits this one does not know.</summary>
public sealed class OutfitShareVersionException(int version) : IOException("Outfit file version " + version + " is not supported.")
{
    public int Version { get; } = version;
}

/// <summary>
/// Outfits as files, to take one to another computer (OV-32). Paths are relative to the repository, so its folder may be
/// anywhere, and the character's folder may have another name there. Everything read is untrusted and checked like a
/// shared preset (<see cref="PresetShareService"/>).
/// </summary>
public static class OutfitShareService
{
    public const string Format = "imm-outfit";
    public const int Version = 1;
    public const string FileExtension = ".imm-outfit.json";

    public static string Serialize(string name, string character, string? game, bool includesState, IReadOnlyList<CombinationPresetState> mods)
    {
        var file = new OutfitShareFile(Format, Version, name, character, game ?? string.Empty, includesState,
            [.. mods.Select(mod => new PresetShareMod(mod.ModRelativePath.Replace('\\', '/'), includesState ? [.. mod.Values] : []))]);
        Validate(file);
        string json = JsonSerializer.Serialize(file, CombinationBundleService.Json);
        return Encoding.UTF8.GetByteCount(json) > PresetShareService.MaxBytes ? throw new PresetShareTooLargeException() : json;
    }

    public static OutfitShareFile Parse(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > PresetShareService.MaxBytes) throw new PresetShareTooLargeException();
        try
        {
            using (JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 }))
            {
                CombinationBundleService.RejectDuplicateJson(document.RootElement);
                // Before its content, which a newer version may have changed: the user is then told what to do.
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("format", out JsonElement format) && format.ValueKind == JsonValueKind.String && format.GetString() == Format
                    && document.RootElement.TryGetProperty("version", out JsonElement version) && version.TryGetInt32(out int number) && number > Version)
                    throw new OutfitShareVersionException(number);
            }
            OutfitShareFile file = JsonSerializer.Deserialize<OutfitShareFile>(json, CombinationBundleService.Json)
                ?? throw new InvalidDataException("The outfit file is empty.");
            Validate(file);
            return file;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("Not a valid outfit file: " + ex.Message, ex);
        }
    }

    /// <param name="character">The character folder of this repository the outfit is for.</param>
    public static OutfitSharePreview Preview(OutfitShareFile file, string character, IEnumerable<string> repositoryMods, string? repositoryGame)
    {
        string from = file.Character + "/";
        PresetShareMod[] mods = [.. file.Mods.Select(mod => mod.RelativePath.StartsWith(from, StringComparison.OrdinalIgnoreCase)
                ? mod with { RelativePath = character + "/" + mod.RelativePath[from.Length..] } : mod)
            .DistinctBy(mod => mod.RelativePath, StringComparer.OrdinalIgnoreCase)];
        var available = repositoryMods.Select(path => path.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool sameGame = string.IsNullOrWhiteSpace(file.Game) || string.IsNullOrWhiteSpace(repositoryGame)
            || string.Equals(file.Game.Trim(), repositoryGame.Trim(), StringComparison.OrdinalIgnoreCase);
        return new(mods, [.. mods.Select(mod => mod.RelativePath).Where(path => !available.Contains(path))], sameGame);
    }

    private static void Validate(OutfitShareFile file)
    {
        static bool IsText(string? text) => text is { Length: <= 200 } && !text.Any(char.IsControl);
        if (file.Format != Format || file.Version != Version || !IsText(file.Name) || string.IsNullOrWhiteSpace(file.Name) || !IsText(file.Game)
            || string.IsNullOrWhiteSpace(file.Character) || file.Mods is null || file.Mods.Count == 0)
            throw new InvalidDataException("Not an outfit file, or an incomplete one.");
        CombinationBundleService.Normalize(file.Character, 1);
        PresetShareService.ValidateMods(file.Mods, file.IncludesPersistentState);
    }
}

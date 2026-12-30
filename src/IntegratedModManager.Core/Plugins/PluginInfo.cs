using System.Text.Json;
using System.Text.RegularExpressions;

namespace IntegratedModManager.Core.Plugins;

/// <summary>Another author's program a plugin works with; named wherever the plugin is.</summary>
public sealed record PluginCredit(string Name, string Author, string License, string Url);

/// <summary>What a plugin does with a Mod: takes one of a loader and makes one of another.</summary>
public sealed record PluginAction(string From, string To, IReadOnlyDictionary<string, string> Label)
{
    /// <summary>What the user can choose for it.</summary>
    public IReadOnlyList<PluginOption> Options { get; init; } = [];

    /// <summary>A file in each Mod it makes, by which one is told from others; empty when a new one cannot take its place.</summary>
    public string Mark { get; init; } = string.Empty;

    /// <summary>What versions before this one made gains from being made again; null when nothing does.</summary>
    public Version? Renew { get; init; }

    /// <summary>Whether it may work while the game runs, with these choices ("option=value"; an option that is not named has its first value).</summary>
    public bool RunsBesideGame(IEnumerable<string> chosen)
        => Options.Any(option => option.BesideGame.Contains(chosen.Where(choice => choice.StartsWith(option.Id + "=", StringComparison.Ordinal)).Select(choice => choice[(option.Id.Length + 1)..]).LastOrDefault() ?? option.Choices[0].Value));
}

/// <summary>A choice of a plugin's action, one of a few values. The first one is used unless the user picks another.</summary>
/// <param name="Text">What it does, in a sentence.</param>
public sealed record PluginOption(string Id, IReadOnlyDictionary<string, string> Name, IReadOnlyDictionary<string, string> Text, IReadOnlyList<(string Value, IReadOnlyDictionary<string, string> Name)> Choices)
{
    /// <summary>Only for a Mod that failed or looks wrong; kept apart from the usual ones.</summary>
    public bool Repair { get; init; }

    /// <summary>About how it works, not about what it makes; kept apart as well.</summary>
    public bool Advanced { get; init; }

    /// <summary>Shown, but cannot be chosen for now: its first value is used whatever was chosen before. The text says why.</summary>
    public bool Unavailable { get; init; }

    /// <summary>The values with which it leaves the game's graphics card alone, so it may work while the game runs.</summary>
    public IReadOnlyCollection<string> BesideGame { get; init; } = [];
}

/// <summary>What a plugin says of itself in its plugin.json, and the plugin list says of it before it is installed.</summary>
/// <param name="Program">The program in the plugin's folder. It is started on its own and never loaded into this app.</param>
public sealed partial record PluginInfo(string Id, Version Version, string Program, IReadOnlyDictionary<string, string> Name, IReadOnlyDictionary<string, string> Text,
    IReadOnlyList<PluginCredit> Credits, IReadOnlyList<PluginAction> Actions)
{
    /// <summary>How this app and a plugin talk to each other. One made for another way is not offered.</summary>
    public const int Protocol = 1;

    /// <summary>Null when it is no plugin this app can use.</summary>
    public static PluginInfo? Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("protocol", out JsonElement protocol) || protocol.ValueKind != JsonValueKind.Number || protocol.GetInt32() != Protocol) return null;
        string id = String(root, "id"), program = String(root, "program");
        if (!IdPattern().IsMatch(id) || !ProgramPattern().IsMatch(program) || !Version.TryParse(String(root, "version"), out Version? version)) return null;
        IReadOnlyDictionary<string, string> name = Texts(root, "name");
        if (name.Count == 0) return null;
        return new(id, version, program, name, Texts(root, "text"),
            [.. Items(root, "credits").Select(item => new PluginCredit(String(item, "name"), String(item, "author"), String(item, "license"), String(item, "url")))
                .Where(credit => credit.Name.Length > 0 && credit.Url.StartsWith("https://", StringComparison.Ordinal))],
            [.. Items(root, "actions").Where(item => String(item, "on") == "mod").Select(item => new PluginAction(String(item, "from"), String(item, "to"), Texts(item, "label"))
            {
                Options = Options(item), Mark = MarkPattern().IsMatch(String(item, "mark")) ? String(item, "mark") : string.Empty,
                Renew = Version.TryParse(String(item, "renew"), out Version? renew) ? renew : null
            }).Where(action => action.Label.Count > 0)]);
    }

    private static PluginOption[] Options(JsonElement action)
        => [.. Items(action, "options").Select(item => new PluginOption(String(item, "id"), Texts(item, "name"), Texts(item, "text"),
                [.. Items(item, "choices").Select(choice => (Value: String(choice, "value"), Name: Texts(choice, "name"))).Where(choice => ValuePattern().IsMatch(choice.Value) && choice.Name.Count > 0)])
            {
                Repair = Is(item, "repair"), Advanced = Is(item, "advanced"), Unavailable = Is(item, "unavailable"),
                BesideGame = [.. Items(item, "choices").Where(choice => Is(choice, "besideGame")).Select(choice => String(choice, "value"))]
            })
            .Where(option => ValuePattern().IsMatch(option.Id) && option.Name.Count > 0 && option.Choices.Count > 1)];

    private static bool Is(JsonElement parent, string name)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    /// <summary>The text of a language of the app ("zh", "en", "ru"), else the English one.</summary>
    public static string Pick(IReadOnlyDictionary<string, string> texts, string language)
        => texts.Where(text => text.Key.StartsWith(language, StringComparison.OrdinalIgnoreCase)).Select(text => text.Value).FirstOrDefault()
            ?? (texts.TryGetValue("en-US", out string? english) ? english : texts.Values.FirstOrDefault() ?? string.Empty);

    internal static string String(JsonElement parent, string name)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    internal static IEnumerable<JsonElement> Items(JsonElement parent, string name)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

    private static Dictionary<string, string> Texts(JsonElement parent, string name)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement texts) && texts.ValueKind == JsonValueKind.Object
            ? texts.EnumerateObject().Where(text => text.Value.ValueKind == JsonValueKind.String).ToDictionary(text => text.Name, text => text.Value.GetString()!, StringComparer.OrdinalIgnoreCase) : [];

    [GeneratedRegex("^[a-z][a-z0-9-]{1,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,29}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValuePattern();

    [GeneratedRegex(@"^\.?[A-Za-z0-9][A-Za-z0-9_-]{0,59}\.[a-z0-9]{1,8}$", RegexOptions.CultureInvariant)]
    private static partial Regex MarkPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,59}\.exe$", RegexOptions.CultureInvariant)]
    private static partial Regex ProgramPattern();
}

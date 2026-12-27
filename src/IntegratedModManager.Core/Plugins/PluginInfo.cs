using System.Text.Json;
using System.Text.RegularExpressions;

namespace IntegratedModManager.Core.Plugins;

/// <summary>Another author's program a plugin works with; named wherever the plugin is.</summary>
public sealed record PluginCredit(string Name, string Author, string License, string Url);

/// <summary>What a plugin does with a Mod: takes one of a loader and makes one of another.</summary>
public sealed record PluginAction(string From, string To, IReadOnlyDictionary<string, string> Label);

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
            [.. Items(root, "actions").Where(item => String(item, "on") == "mod").Select(item => new PluginAction(String(item, "from"), String(item, "to"), Texts(item, "label"))).Where(action => action.Label.Count > 0)]);
    }

    /// <summary>The text of a language of the app ("zh", "en", "ru"), else the English one.</summary>
    public static string Pick(IReadOnlyDictionary<string, string> texts, string language)
        => texts.Where(text => text.Key.StartsWith(language, StringComparison.OrdinalIgnoreCase)).Select(text => text.Value).FirstOrDefault()
            ?? (texts.TryGetValue("en-US", out string? english) ? english : texts.Values.FirstOrDefault() ?? string.Empty);

    internal static string String(JsonElement parent, string name)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    internal static IEnumerable<JsonElement> Items(JsonElement parent, string name)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

    private static Dictionary<string, string> Texts(JsonElement parent, string name)
        => parent.TryGetProperty(name, out JsonElement texts) && texts.ValueKind == JsonValueKind.Object
            ? texts.EnumerateObject().Where(text => text.Value.ValueKind == JsonValueKind.String).ToDictionary(text => text.Name, text => text.Value.GetString()!, StringComparer.OrdinalIgnoreCase) : [];

    [GeneratedRegex("^[a-z][a-z0-9-]{1,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,59}\.exe$", RegexOptions.CultureInvariant)]
    private static partial Regex ProgramPattern();
}

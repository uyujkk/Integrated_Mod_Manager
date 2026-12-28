using System.Text.Json;

namespace IntegratedModManager.Core.Infrastructure;

/// <summary>Whether the app starts itself again as administrator, which the user chose in Settings.</summary>
public static class StartupElevation
{
    public const string SettingName = "StartAsAdministrator";

    /// <summary>
    /// Not when it has the rights, not a second time when Windows did not give them, and not for the first start of an update:
    /// that one reports to the updater, which a program with other rights could not.
    /// </summary>
    public static bool IsNeeded(bool chosen, bool elevated, bool restarted, bool updateTrial) => chosen && !elevated && !restarted && !updateTrial;

    /// <summary>The choice in beta-shell.json, read before anything else of the app runs; false when it cannot be read.</summary>
    public static bool IsChosen(string shellConfig)
    {
        try
        {
            using JsonDocument config = JsonDocument.Parse(File.ReadAllText(shellConfig)); // Skips a byte order mark.
            return config.RootElement.ValueKind == JsonValueKind.Object
                && config.RootElement.TryGetProperty(SettingName, out JsonElement value) && value.ValueKind == JsonValueKind.True;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }
}

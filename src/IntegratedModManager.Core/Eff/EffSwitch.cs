using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Eff;

/// <summary>
/// A key section of an EFF Mod that only goes through fixed values: "$hat=0,1". Its next value can be written to state.ini,
/// so the switch works without its key. In the open world most keys, with Ctrl, Alt or Shift as well, are the game's too.
/// </summary>
public static class EffSwitch
{
    /// <summary>The section's values, one variable a line; empty when it does more than go through them.</summary>
    public static string Read(IEnumerable<string> body)
    {
        var found = new List<string>();
        int steps = 0;
        foreach (string line in body.Select(line => line.Trim()).Where(line => line.Length > 0))
        {
            int equals = line.IndexOf('=');
            if (equals <= 0) return string.Empty;
            string name = line[..equals].Trim(), value = line[(equals + 1)..].Trim();
            if (name.ToLowerInvariant() is "key" or "label") continue;
            if (name.Equals("type", StringComparison.OrdinalIgnoreCase))
            {
                if (!value.Equals("cycle", StringComparison.OrdinalIgnoreCase)) return string.Empty;
                continue;
            }
            string?[] values = [.. value.Split(',').Select(EffModManifest.Number)];
            if (!EffModManifest.IsVariable(name) || values.Length < 2 || values.Contains(null) || (steps != 0 && steps != values.Length)) return string.Empty;
            steps = values.Length;
            found.Add(name + "=" + string.Join(",", values));
        }
        return string.Join("\n", found);
    }

    /// <summary>
    /// What the key would set now: the values after the ones the Mod has, and the first ones after the last. Null when the Mod
    /// is at none of them, or does not name each variable exactly once.
    /// </summary>
    public static IReadOnlyList<ModPersistentValue>? Next(string cycle, IReadOnlyList<ModPersistentValue> now)
    {
        if (cycle.Length == 0) return null;
        var parts = new List<(ModPersistentValue Now, string[] Values)>();
        foreach (string line in cycle.Split('\n'))
        {
            string[] pair = line.Split('=');
            ModPersistentValue[] named = [.. now.Where(value => value.Variable == pair[0])];
            if (named.Length != 1) return null;
            parts.Add((named[0], pair[1].Split(',')));
        }
        int steps = parts[0].Values.Length;
        int at = Enumerable.Range(0, steps).FirstOrDefault(step => parts.All(part => part.Values[step] == EffModManifest.Number(part.Now.Value)), -1);
        return at < 0 ? null : [.. parts.Select(part => part.Now with { Value = part.Values[(at + 1) % steps], StateFile = null })];
    }
}

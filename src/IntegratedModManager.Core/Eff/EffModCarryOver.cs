using System.Text;

namespace IntegratedModManager.Core.Eff;

/// <summary>
/// A converted Mod that is made again takes over what the user had: its id, by which EFF knows its saved values, the
/// names, keys and first values of its switches, and its pictures.
/// </summary>
public static class EffModCarryOver
{
    private static readonly string[] Pictures = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"];

    /// <summary>Changes <paramref name="made"/>, which is not in use yet; nothing in <paramref name="old"/>.</summary>
    /// <returns>The switches of the old one that could not be kept as they were, by their names.</returns>
    public static IReadOnlyList<string> Into(string old, string made)
    {
        EffModManifest before = EffModManifest.Read(old) ?? throw new IOException("mod.ini cannot be read: " + old);
        IReadOnlyList<EffModSwitch> had = EffModTuning.Read(old);
        SetId(Path.Combine(made, EffModManifest.FileName), before.Id);
        foreach (string picture in Directory.EnumerateFiles(old).Where(path => Pictures.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)))
            File.Copy(picture, Path.Combine(made, Path.GetFileName(picture)), overwrite: true);

        // A switch is the same one when it turns the same variable; its section may be named otherwise.
        ILookup<string, EffModSwitch> has = EffModTuning.Read(made).ToLookup(item => item.Variable, StringComparer.Ordinal);
        var changes = new List<(EffModSwitch Old, EffSwitchChange Change)>();
        var lost = new List<string>();
        foreach (IGrouping<string, EffModSwitch> same in had.GroupBy(item => item.Variable, StringComparer.Ordinal))
        {
            EffModSwitch[] now = [.. has[same.Key]];
            foreach ((EffModSwitch item, int index) in same.Select((item, index) => (item, index)))
            {
                if (index >= now.Length) { lost.Add(item.Name); continue; }
                string? first = now[index].Values.Contains(item.Default) ? item.Default : null;
                if (first is null) lost.Add(item.Name);
                changes.Add((item, new(now[index].Id, item.Name, item.Key, first)));
            }
        }
        // All at once, so that two may have changed their keys; one by one when something in it is not possible.
        if (!TryWrite(made, [.. changes.Select(change => change.Change)]))
            lost.AddRange(changes.Where(change => !TryWrite(made, [change.Change])).Select(change => change.Old.Name));
        return [.. lost.Distinct()];
    }

    private static bool TryWrite(string folder, IReadOnlyList<EffSwitchChange> changes)
    {
        try
        {
            foreach (EffTuningEdit edit in EffModTuning.Plan(folder, changes).Edits) File.WriteAllBytes(edit.Path, edit.After);
            return true;
        }
        catch (ArgumentException) { return false; }
    }

    private static void SetId(string path, string id)
    {
        string text = File.ReadAllText(path, Encoding.UTF8);
        string[] rows = text.Split('\n');
        bool inside = false;
        for (int at = 0; at < rows.Length; at++)
        {
            string row = rows[at].Trim().TrimStart('\uFEFF');
            if (row.StartsWith('[')) inside = row == "[Mod]";
            else if (inside && row.Split('=')[0].Trim() == "id")
            {
                rows[at] = "id=" + id + (rows[at].EndsWith('\r') ? "\r" : string.Empty);
                File.WriteAllText(path, string.Join('\n', rows), new UTF8Encoding(false));
                return;
            }
        }
        throw new InvalidDataException("The new Mod has no id.");
    }
}

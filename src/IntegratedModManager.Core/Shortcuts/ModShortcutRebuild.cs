using IntegratedModManager.Core.Configuration;

namespace IntegratedModManager.Core.Shortcuts;

/// <summary>
/// A Mod's bindings after its files were replaced by a newer version (external review P2-30): the ones the user wrote
/// are kept as they are, and the ones read from the old files are read again from the new ones.
/// </summary>
public static class ModShortcutRebuild
{
    /// <summary>
    /// The user's bindings (those without an automatic description) first, in their order, then a fresh automatic
    /// binding for each detected key the user has not bound, up to <paramref name="limit"/> in all.
    /// </summary>
    public static List<ShortcutBinding> Merge(IReadOnlyList<ShortcutBinding> existing, IReadOnlyList<DetectedModShortcut> detected,
        Func<DetectedModShortcut, ShortcutBinding> createAutomatic, int limit)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(detected);
        ArgumentNullException.ThrowIfNull(createAutomatic);
        List<ShortcutBinding> merged = existing.Where(binding => !binding.HasAutoDescription).Take(limit).ToList();
        var manualKeys = new HashSet<string>(merged.Select(binding => binding.Shortcut), StringComparer.OrdinalIgnoreCase);
        foreach (DetectedModShortcut shortcut in detected)
        {
            if (merged.Count >= limit) break;
            if (manualKeys.Contains(shortcut.Shortcut)) continue;
            merged.Add(createAutomatic(shortcut));
        }
        return merged;
    }
}

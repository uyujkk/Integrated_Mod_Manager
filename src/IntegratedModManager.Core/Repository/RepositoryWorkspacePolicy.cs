using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Repository;

public enum RepositoryWorkspaceView { List, Covers, Presets }

public readonly record struct RepositoryWorkspaceLayout(
    double CategoryWidth, double DetailWidth, bool InlineDetails, int CoverColumns, double CoverWidth);

/// <summary>How large the cover view draws its cards.</summary>
public enum RepositoryCoverSize { Small, Medium, Large }

/// <summary>Cover cards in the gallery: the repeater width, the row length and the card sizes.</summary>
public readonly record struct RepositoryCoverGrid(
    double GalleryWidth, int Columns, double MinItemWidth, double ItemHeight, double PreviewHeight, double CardWidth);

/// <summary>How the details colour a Mod's deployment state.</summary>
public enum ModStateTone { Neutral, Deployed, NotDeployed }

/// <summary>The Mod list's state chips: every Mod, the deployed ones, or the rest.</summary>
public enum ModStateFilter { All, Deployed, NotDeployed }

/// <summary>The three settings a repository needs before its first deployment.</summary>
public readonly record struct RepositorySetup(bool HasGame, bool HasRepositoryFolder, bool HasDeployTarget)
{
    public const int Total = 3;

    public int Done => (HasGame ? 1 : 0) + (HasRepositoryFolder ? 1 : 0) + (HasDeployTarget ? 1 : 0);

    public bool IsComplete => Done == Total;
}

/// <summary>Why the Mod list shows nothing, which decides its message and whether it offers an import.</summary>
public enum ModListEmptyKind { None, NoMatches, NoMods, NoCharacter }

/// <summary>Pure presentation rules; switching a view never changes a deployment or saved preset.</summary>
public static class RepositoryWorkspacePolicy
{
    // Reserve the majority of a short viewport for browsable presets and members.
    // Recovery details scroll independently; its primary action stays outside that scroll.
    public static double StackedRecoveryHeight(double viewportHeight)
        => Math.Clamp((double.IsFinite(viewportHeight) ? Math.Max(0, viewportHeight) : 0) * .35, 120, 220);

    /// <summary>
    /// How high the presets are drawn: as high as the view, but never so low that their lists have no room for an entry. A
    /// lower view scrolls. With saving and restoring below the lists instead of beside them, they need more.
    /// </summary>
    public static double PresetsHeight(double viewportHeight, bool inlineRecovery)
        => Math.Max(double.IsFinite(viewportHeight) ? viewportHeight : 0, inlineRecovery ? 360 : 590);

    public static bool InlineCombinationRecovery(double width, double height)
        => double.IsFinite(width) && (width >= 780
            || (width >= 720 && double.IsFinite(height) && height > 0 && height < 420));

    /// <summary>The narrowest a dragged character column or details pane may get (stage J7-b).</summary>
    public const double MinCharacterWidth = 200;
    public const double MaxCharacterWidth = 360;
    public const double MinDetailWidth = 320;
    public const double MaxDetailWidth = 560;
    /// <summary>The Mod list keeps at least this much width between the two dragged columns.</summary>
    public const double MinModListWidth = 280;
    /// <summary>The space each column splitter takes between two panes.</summary>
    public const double SplitterWidth = 12;

    /// <summary>
    /// The layout with the widths the user dragged the splitters to, when there are any: each within its bounds, and
    /// never so wide that the Mod list gets less than <see cref="MinModListWidth"/>.
    /// </summary>
    public static RepositoryWorkspaceLayout Layout(double availableWidth, double? characterWidth, double? detailWidth)
    {
        RepositoryWorkspaceLayout layout = Layout(availableWidth);
        double width = double.IsFinite(availableWidth) ? Math.Max(0, availableWidth) : 0;
        double category = layout.CategoryWidth;
        if (characterWidth is double wantedCategory && double.IsFinite(wantedCategory))
        {
            double room = width - MinModListWidth - SplitterWidth - (layout.InlineDetails ? layout.DetailWidth + SplitterWidth : 0);
            category = Math.Clamp(wantedCategory, MinCharacterWidth, Math.Max(MinCharacterWidth, Math.Min(MaxCharacterWidth, room)));
        }
        double detail = layout.DetailWidth;
        if (layout.InlineDetails && detailWidth is double wantedDetail && double.IsFinite(wantedDetail))
        {
            double room = width - category - MinModListWidth - 2 * SplitterWidth;
            detail = Math.Clamp(wantedDetail, MinDetailWidth, Math.Max(MinDetailWidth, Math.Min(MaxDetailWidth, room)));
        }
        return layout with { CategoryWidth = category, DetailWidth = detail };
    }

    public static RepositoryWorkspaceLayout Layout(double availableWidth)
    {
        double width = double.IsFinite(availableWidth) ? Math.Max(0, availableWidth) : 0;
        // Wide enough for an avatar, a short character name and its Mod count without an ellipsis.
        double category = width >= 1200 ? 220 : width >= 700 ? 200 : 176;
        bool inline = width >= 980;
        double detail = inline ? Math.Clamp(width * .30, 336, 480) : 0;
        double gallery = Math.Max(160, width - category - 12);
        int columns = Math.Clamp((int)Math.Floor((gallery + 12) / 236), 1, 8);
        double cover = Math.Max(140, (gallery - (columns - 1) * 12) / columns);
        return new(category, detail, inline, columns, cover);
    }

    /// <summary>
    /// The state labels are localized text, so the caller passes the labels of the current
    /// language: copied or linked reads as deployed, the missing label as not deployed.
    /// </summary>
    public static ModStateTone StateTone(string? state, string notDeployedLabel, params string[] deployedLabels)
        => string.IsNullOrEmpty(state) ? ModStateTone.Neutral
            : deployedLabels.Any(label => string.Equals(state, label, StringComparison.CurrentCultureIgnoreCase)) ? ModStateTone.Deployed
            : string.Equals(state, notDeployedLabel, StringComparison.CurrentCultureIgnoreCase) ? ModStateTone.NotDeployed
            : ModStateTone.Neutral;

    /// <summary>
    /// A Mod path shown from inside the repository ("…\Character\Mod"), so the Mod name survives
    /// an end ellipsis; paths outside the repository, or without one, stay whole.
    /// </summary>
    public static string DisplayPath(string? repositoryRoot, string path)
    {
        string root = (repositoryRoot ?? string.Empty).Trim();
        if (root.Length == 0) return path;
        string relative = Path.GetRelativePath(root, path);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? path
            : "…" + Path.DirectorySeparatorChar + relative;
    }

    public static bool MatchesStateFilter(ModStateTone tone, ModStateFilter filter) => filter switch
    {
        ModStateFilter.Deployed => tone == ModStateTone.Deployed,
        ModStateFilter.NotDeployed => tone != ModStateTone.Deployed,
        _ => true
    };

    /// <summary>
    /// The deployed Mod of the same character that deploying <paramref name="currentName"/> would
    /// replace, or null when nothing else is deployed.
    /// </summary>
    public static string? ReplacedByDeploy(IEnumerable<(string Name, ModStateTone Tone)> siblings, string currentName)
        => siblings.Where(sibling => sibling.Tone == ModStateTone.Deployed
                && !string.Equals(sibling.Name, currentName, StringComparison.OrdinalIgnoreCase))
            .Select(sibling => sibling.Name)
            .FirstOrDefault();

    /// <summary>Items whose name contains the trimmed keyword, ignoring case, in their original order.</summary>
    public static IEnumerable<T> FilterByName<T>(IEnumerable<T> items, Func<T, string> name, string? keyword)
    {
        string term = (keyword ?? string.Empty).Trim();
        return term.Length == 0 ? items : items.Where(item => name(item).Contains(term, StringComparison.CurrentCultureIgnoreCase));
    }

    public static bool MatchesQuery(string name, string category, string? query)
    {
        string[] terms = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return terms.All(term => name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || category.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    public static string? PreserveSelection(IEnumerable<string> paths, string? selectedPath)
    {
        string[] available = paths.ToArray();
        return available.FirstOrDefault(path => string.Equals(path, selectedPath, StringComparison.OrdinalIgnoreCase))
            ?? available.FirstOrDefault();
    }

    /// <summary>What a cover card needs besides the picture: its two lines of text, its margins and its frame.</summary>
    public const double CoverTextHeight = 72;

    /// <summary>
    /// Cards keep the minimum of their size and stretch to fill the row (up to eight). The picture is 16:9 across the
    /// whole card, but the card is never higher than the view, so a short window still shows a whole row; it then holds
    /// more and narrower cards instead of pictures with empty sides.
    /// </summary>
    public static RepositoryCoverGrid CoverGrid(double viewerWidth, double viewerHeight, RepositoryCoverSize size = RepositoryCoverSize.Medium)
    {
        double width = double.IsFinite(viewerWidth) ? viewerWidth : 0;
        double height = double.IsFinite(viewerHeight) ? viewerHeight : 0;
        double gallery = Math.Max(140, width - 24);
        double smallest = size switch { RepositoryCoverSize.Small => 200, RepositoryCoverSize.Large => 440, _ => 280 };
        int columns = Math.Clamp((int)Math.Floor((gallery + 8) / (smallest + 8)), 1, 8);
        double highest = Math.Max(140, height - 8);
        double Card(int count) => Math.Floor((gallery - (count - 1) * 8) / count);
        double Height(double card) => Math.Round((card - 14) * 9 / 16) + CoverTextHeight;
        int natural = columns;
        while (columns < 8 && Height(Card(columns)) > highest && Card(columns + 1) >= 200) columns++;
        double card = Card(columns), itemHeight = Math.Min(Height(card), highest);
        return new(gallery, columns, columns > natural ? card - 8 : Math.Min(smallest, gallery), itemHeight, itemHeight - CoverTextHeight, card);
    }

    public static ModListEmptyKind EmptyKind(int totalMods, int visibleMods, bool hasCharacter)
        => visibleMods > 0 ? ModListEmptyKind.None
            : totalMods > 0 ? ModListEmptyKind.NoMatches
            : hasCharacter ? ModListEmptyKind.NoMods
            : ModListEmptyKind.NoCharacter;

    /// <summary>
    /// A finished background download pre-selects the new Mod when the user is away from the
    /// Repository page (or nothing is selected yet), without interrupting active browsing there.
    /// </summary>
    public static bool ShouldSelectDownloadedMod(bool repositoryPageShown, bool hasSelectedCharacter)
        => !repositoryPageShown || !hasSelectedCharacter;

    /// <summary>
    /// Preserves the character list's scroll position across refreshes of the same repository and
    /// search filter so deploying or updating a Mod does not jump the list back to the top.
    /// </summary>
    public static bool ShouldRestoreCharacterScrollOffset(
        string? previousSourcePath,
        string? currentSourcePath,
        string? previousSearch,
        string? currentSearch,
        double savedOffset)
        => double.IsFinite(savedOffset)
            && savedOffset > 0
            && !string.IsNullOrWhiteSpace(previousSourcePath)
            && string.Equals(previousSourcePath.Trim(), (currentSourcePath ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
            && string.Equals((previousSearch ?? string.Empty).Trim(), (currentSearch ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Reference-counted workspace busy depth so overlapping operations do not unlock early.</summary>
    public static int NextBusyDepth(int currentDepth, bool busy)
        => Math.Max(0, currentDepth + (busy ? 1 : -1));

    /// <summary>
    /// Whether renaming, deleting or deploying <paramref name="folder"/> would touch an unfinished download: one of
    /// <paramref name="activeDownloadPaths"/> (the folders downloads install into or extract to) is the folder itself or
    /// inside it. The page stays usable during downloads, so without this a character renamed mid-download would leave
    /// the Mod's files and its install record at the old path.
    /// </summary>
    public static bool TouchesActiveDownload(string? folder, IEnumerable<string> activeDownloadPaths)
        => !string.IsNullOrWhiteSpace(folder)
            && activeDownloadPaths.Any(active => !string.IsNullOrWhiteSpace(active) && PathSafety.IsSameOrInside(active, folder));
}

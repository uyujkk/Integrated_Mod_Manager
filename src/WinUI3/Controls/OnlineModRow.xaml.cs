using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>One online Mod in the list view, bound to the same <see cref="OnlineModTileViewModel"/> as a grid tile.</summary>
public sealed partial class OnlineModRow : UserControl, IOnlineModView
{
    /// <summary>From this row width the stats get their own aligned columns before the buttons.</summary>
    public const double WideRowWidth = 820;

    // Below this row width the picture is smaller, so the line under the title keeps room for all three stats.
    private const double NarrowRowWidth = 560;

    // Each stat's column width on a wide row, so the numbers start at the same place on every row.
    private const double LikesColumn = 70, ViewsColumn = 84, DownloadsColumn = 76;

    private bool _wide;

    public OnlineModRow(OnlineModTileViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public OnlineModTileViewModel ViewModel { get; }

    public Image Preview => PreviewImage;

    public ContentControl Author => AuthorHost;

    public ContentControl Installed => InstalledHost;

    public Border Card => CardBorder;

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        PreviewColumn.Width = new GridLength(e.NewSize.Width < NarrowRowWidth ? 132 : 176);
        bool wide = e.NewSize.Width >= WideRowWidth;
        if (wide == _wide) return;
        _wide = wide;
        if (wide)
        {
            // The stats leave the line under the title, which keeps the update time, and line up in their own columns.
            MetaRow.Children.Remove(StatsPanel);
            WideStatsHost.Child = StatsPanel;
            StatsPanel.Spacing = 0;
            LikesCell.Width = LikesColumn;
            ViewsCell.Width = ViewsColumn;
            DownloadsCell.Width = DownloadsColumn;
        }
        else
        {
            WideStatsHost.Child = null;
            // After the loader tag, where they were.
            MetaRow.Children.Insert(1, StatsPanel);
            StatsPanel.Spacing = 12;
            LikesCell.Width = ViewsCell.Width = DownloadsCell.Width = double.NaN;
        }
    }
}

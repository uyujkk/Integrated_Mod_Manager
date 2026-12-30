using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>
/// What the backups and caches take, as one bar with a coloured part for each, and which colour is which below it. A kind
/// keeps its colour whatever else is there; one that takes nothing is left out here and still has its row in the list.
/// </summary>
public sealed partial class StorageBar : UserControl
{
    private const double BarHeight = 22, Round = 6, InnerRound = 2, Gap = 2, Narrowest = 4;

    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows), typeof(object), typeof(StorageBar), new PropertyMetadata(null, (bar, _) => ((StorageBar)bar).Render()));

    public static readonly DependencyProperty TotalProperty = DependencyProperty.Register(
        nameof(Total), typeof(string), typeof(StorageBar), new PropertyMetadata(string.Empty, (bar, _) => ((StorageBar)bar)._total.Text = ((StorageBar)bar).Total));

    private readonly TextBlock _total = new() { Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], TextWrapping = TextWrapping.Wrap };
    private readonly Grid _parts = new() { Height = BarHeight, ColumnSpacing = Gap };
    private readonly FlowPanel _legend = new() { HorizontalSpacing = 16, VerticalSpacing = 4 };

    public StorageBar()
    {
        AutomationProperties.SetAutomationId(_total, "StorageTotal");
        Content = new StackPanel { Spacing = 10, Children = { _total, _parts, _legend } };
    }

    /// <summary>A list of <see cref="StorageRow"/>.</summary>
    public object? Rows { get => GetValue(RowsProperty); set => SetValue(RowsProperty, value); }

    public string Total { get => (string)GetValue(TotalProperty); set => SetValue(TotalProperty, value); }

    /// <summary>The colour of a kind, for the bar, the legend and the list; it follows the theme.</summary>
    public static Style FillOf(StorageKind kind) => (Style)Application.Current.Resources["StorageFill" + kind];

    private void Render()
    {
        _parts.Children.Clear();
        _parts.ColumnDefinitions.Clear();
        _legend.Children.Clear();
        StorageRow[] rows = [.. (Rows as IReadOnlyList<StorageRow> ?? []).Where(row => row.Bytes > 0)];
        double all = rows.Sum(row => (double)row.Bytes);
        if (rows.Length == 0) _parts.Children.Add(new Border { CornerRadius = new CornerRadius(Round), Style = (Style)Application.Current.Resources["StorageFillNone"] });
        for (int at = 0; at < rows.Length; at++)
        {
            StorageRow row = rows[at];
            double left = at == 0 ? Round : InnerRound, right = at == rows.Length - 1 ? Round : InnerRound;
            // However little it is, it can be seen and pointed at.
            _parts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(row.Bytes / all, GridUnitType.Star), MinWidth = Narrowest });
            var part = new Border { Style = FillOf(row.Kind), CornerRadius = new CornerRadius(left, right, right, left) };
            ToolTipService.SetToolTip(part, $"{row.Header} · {row.Size} · {row.Bytes / all:0.#%}");
            Grid.SetColumn(part, at);
            _parts.Children.Add(part);
            _legend.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children = { Dot(row.Kind), new TextBlock { Text = row.Header, Style = (Style)Application.Current.Resources["CaptionTextStyle"], VerticalAlignment = VerticalAlignment.Center } }
            });
        }
    }

    private static Border Dot(StorageKind kind) => new() { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), VerticalAlignment = VerticalAlignment.Center, Style = FillOf(kind) };
}

using System.Globalization;
using IntegratedModManager.Core.Eff;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace ModFolderCopier.WinUI;

// The Performance page, for an EFF repository only: how smoothly the game ran and how much of it was EFF, from what EFF
// writes in its log, and what each Mod takes from the newest report the user exported in EFF's panel. The figures of this
// moment are in EFF's own small window, which the panel stays clear of.
internal sealed partial class ShortcutOverlayController
{
    private const double CurveHeight = 46;
    private SelectorBarItem? _performanceTab;
    private StackPanel? _performancePanel;
    private DispatcherQueueTimer? _performanceTimer;
    private bool _performanceReading;

    private StackPanel BuildPerformancePage()
    {
        _performancePanel = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetAutomationId(_performancePanel, "OverlayPerformancePanel");
        if (_performanceTimer is null)
        {
            _performanceTimer = _dispatcher.CreateTimer();
            _performanceTimer.Interval = TimeSpan.FromSeconds(5);
            _performanceTimer.Tick += async (_, _) => await ReadPerformanceAsync();
        }
        return _performancePanel;
    }

    // The tab is there for EFF only; whoever was on the page is taken to the Mods.
    private void UpdatePerformanceTab()
    {
        if (_performanceTab is not { } tab) return;
        tab.Visibility = _actions.UsesEff ? Visibility.Visible : Visibility.Collapsed;
        if (!_actions.UsesEff && Page == OverlayPage.Performance) ShowPage(OverlayPage.Mods);
        else if (Page == OverlayPage.Performance) StartPerformance();
    }

    private void StartPerformance()
    {
        if (_performanceTimer is not { IsRunning: false } timer) return;
        timer.Start();
        _ = ReadPerformanceAsync();
    }

    private async Task ReadPerformanceAsync()
    {
        if (Window is null || !_shortcuts.OverlayVisible || BallShown || Page != OverlayPage.Performance || _actions.IsClosing)
        {
            _performanceTimer?.Stop();
            return;
        }
        if (_performanceReading) return;
        _performanceReading = true;
        try
        {
            EffPerformance? read = await _actions.ReadEffPerformanceAsync();
            if (Window is not null && Page == OverlayPage.Performance) ShowPerformance(read);
        }
        catch (Exception ex) { _actions.LogIssue("Read EFF's performance figures", ex); }
        finally { _performanceReading = false; }
    }

    private void ShowPerformance(EffPerformance? read)
    {
        if (_performancePanel is not { } panel) return;
        panel.Children.Clear();
        EffFrameSample? now = read?.Samples.LastOrDefault();
        if (now is null) panel.Children.Add(Words(T("OverlayPerformance.None"), .85));
        else
        {
            bool fresh = now.IsFresh(DateTime.Now.TimeOfDay);
            var figures = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
            for (int column = 0; column < 3; column++) figures.ColumnDefinitions.Add(new ColumnDefinition());
            figures.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            figures.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            void Add(int place, string name, string value, string hint)
            {
                var box = new StackPanel { Children = { Words(name, .7, 11), Words(value, 1, 17) } };
                ToolTipService.SetToolTip(box, hint);
                Grid.SetColumn(box, place % 3);
                Grid.SetRow(box, place / 3);
                figures.Children.Add(box);
            }
            Add(0, T("OverlayPerformance.Fps"), Figure(now.Fps, "0"), T("OverlayPerformance.FpsHint"));
            Add(1, T("OverlayPerformance.P95"), Figure(now.P95Ms, "0.0") + " ms", T("OverlayPerformance.P95Hint"));
            Add(2, T("OverlayPerformance.P99"), Figure(now.P99Ms, "0.0") + " ms", T("OverlayPerformance.P99Hint"));
            Add(3, T("OverlayPerformance.Longest"), Figure(now.MaxMs, "0") + " ms", T("OverlayPerformance.LongestHint"));
            Add(4, T("OverlayPerformance.Eff"), Figure(now.EffMs, "0.00") + " ms", T("OverlayPerformance.EffHint"));
            Add(5, T("OverlayPerformance.Share"), Figure(now.EffShare * 100, "0.0") + "%", T("OverlayPerformance.ShareHint"));
            panel.Children.Add(figures);
            if (read!.Samples.Count > 1) panel.Children.Add(Curve(read.Samples));
            string at = now.At.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
            panel.Children.Add(Words(fresh ? T("OverlayPerformance.At", at) : T("OverlayPerformance.Old", at), .7, 11));
            if (now.ModsHidden) panel.Children.Add(Words(T("OverlayPerformance.Hidden"), 1, 12));
        }
        if (read?.Report is { } report) AddReport(panel, report);
        else panel.Children.Add(Words(T("OverlayPerformance.NoReport"), .7, 11));
        var open = new Button
        {
            Content = T("OverlayPerformance.OpenPanel"), Style = SecondaryButton, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), FontSize = 12
        };
        AutomationProperties.SetAutomationId(open, "OverlayOpenEffPanel");
        ToolTipService.SetToolTip(open, T("OverlayPerformance.OpenPanelHint"));
        open.Click += (_, _) => _ = _actions.RunAsync("Open EFF's panel", _actions.OpenEffPanelAsync);
        panel.Children.Add(open);
        QueueFit();
    }

    private void AddReport(StackPanel panel, EffPerformanceReport report)
    {
        bool chinese = _actions.IsChinese;
        panel.Children.Add(Words(T("OverlayPerformance.Report", report.WrittenUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)), .7, 11));
        string headline = chinese ? report.HeadlineZh : report.HeadlineEn, detail = chinese ? report.DetailZh : report.DetailEn;
        if (headline.Length > 0) panel.Children.Add(Words(headline, 1, 13));
        if (detail.Length > 0) panel.Children.Add(Words(detail, .8, 12));
        string memory = T("OverlayPerformance.Memory", Size(report.MemoryMb));
        if (report.VideoMemoryMb is { } video) memory = T("OverlayPerformance.VideoMemory", Size(video), Size(report.VideoMemoryBudgetMb ?? 0)) + " · " + memory;
        panel.Children.Add(Words(memory, 1, 12));
        foreach (EffModCost mod in report.Mods.Take(6))
        {
            var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
            TextBlock name = Words(mod.Name, mod.InScene ? 1 : .6, 12), size = Words(Size(mod.VideoMemoryBytes / 1048576.0), mod.InScene ? 1 : .6, 12);
            (name.TextWrapping, name.TextTrimming, name.MaxLines) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, 1);
            ToolTipService.SetToolTip(row, T(mod.InScene ? "OverlayPerformance.ModInScene" : "OverlayPerformance.ModNotInScene", mod.Name, mod.Vertices.ToString("N0", CultureInfo.CurrentCulture)));
            Grid.SetColumn(size, 1);
            row.Children.Add(name);
            row.Children.Add(size);
            panel.Children.Add(row);
        }
    }

    // The frame rate of the last samples; the lower edge is no frames at all, so a small dip stays small.
    private Canvas Curve(IReadOnlyList<EffFrameSample> samples)
    {
        var canvas = new Canvas { Height = CurveHeight, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(canvas, T("OverlayPerformance.Curve"));
        ToolTipService.SetToolTip(canvas, T("OverlayPerformance.Curve"));
        double most = Math.Max(1, samples.Max(sample => sample.Fps));
        void Draw()
        {
            canvas.Children.Clear();
            if (canvas.ActualWidth <= 0) return;
            var line = new Polyline { Stroke = Look.AccentBrush, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
            for (int index = 0; index < samples.Count; index++)
                line.Points.Add(new Point(index * canvas.ActualWidth / (samples.Count - 1), 1 + (1 - samples[index].Fps / most) * (CurveHeight - 2)));
            canvas.Children.Add(line);
        }
        canvas.SizeChanged += (_, _) => Draw();
        return canvas;
    }

    private TextBlock Words(string text, double opacity, double size = 12)
        => new() { Text = text, FontSize = size, Opacity = opacity, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap };

    private static string Figure(double value, string format) => value.ToString(format, CultureInfo.CurrentCulture);

    private static string Size(double megabytes) => megabytes >= 1024 ? Figure(megabytes / 1024, "0.0") + " GB" : Figure(megabytes, "0") + " MB";
}

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace ModFolderCopier.WinUI;

/// <summary>What a plugin is doing: how far it is, in which step and for how long, with the key lines of its log running under it.</summary>
internal sealed partial class PluginJobView : StackPanel
{
    private readonly AppServices _services;
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 100 };
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly TextBlock _side = new() { Style = (Style)Application.Current.Resources["CaptionTextStyle"], VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _log = new() { Style = (Style)Application.Current.Resources["CaptionTextStyle"], TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly ScrollViewer _scroll;
    private readonly Border _frame;
    private readonly DispatcherQueueTimer _timer;
    private PluginJob? _job;
    private int _shownLines;
    private double _target;
    private DateTime _ticked;

    public PluginJobView(AppServices services, double logHeight)
    {
        _services = services;
        Spacing = 8;
        var head = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { _text, _side } };
        Grid.SetColumn(_side, 1);
        _scroll = new ScrollViewer { Content = _log, Height = logHeight, Padding = ScrollGutter.Right, HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _frame = new Border { Style = (Style)Application.Current.Resources["InsetBorderStyle"], Padding = new Thickness(10, 6, 2, 6), Child = _scroll };
        Children.Add(head);
        Children.Add(_bar);
        Children.Add(_frame);
        AutomationProperties.SetAutomationId(_text, "PluginJobText");
        AutomationProperties.SetLiveSetting(_text, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_log, "PluginJobLog");
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(60);
        _timer.Tick += (_, _) => Tick();
        Unloaded += (_, _) => _timer.Stop();
        Loaded += (_, _) => { if (_job is not null) _timer.Start(); };
    }

    public void Show(PluginJob? job)
    {
        if (job != _job)
        {
            _job = job;
            (_shownLines, _target, _log.Text) = (0, 0, string.Empty);
            Stop();
            // One that was watched before is shown as it is, not run through again.
            if (job is { Log.Count: > 40 }) Append(job.Log.Count);
        }
        if (job is null) return;
        AutomationProperties.SetName(_bar, job.ModName);
        _text.Text = job.Text;
        _bar.Visibility = job.State is PluginJobState.Asking or PluginJobState.Running ? Visibility.Visible : Visibility.Collapsed;
        _bar.IsIndeterminate = job.Percent is null;
        if (job.Percent is { } percent && percent != _target) MoveTo(percent);
        _frame.Visibility = job.Log.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowTime();
        if (IsLoaded) _timer.Start();
    }

    private Storyboard? _moving;

    private void Stop()
    {
        _moving?.Stop();
        _moving = null;
        _bar.Value = 0;
    }

    // It glides from one number to the next.
    private void MoveTo(double percent)
    {
        double from = _bar.Value;
        _target = percent;
        _moving?.Stop();
        _bar.Value = percent;
        if (_services.Appearance.ReduceAnimations() || !IsLoaded) return;
        var slide = new DoubleAnimation { From = Math.Min(from, percent), To = percent, Duration = TimeSpan.FromMilliseconds(450), EnableDependentAnimation = true };
        Storyboard.SetTarget(slide, _bar);
        Storyboard.SetTargetProperty(slide, "Value");
        _moving = new Storyboard { Children = { slide } };
        _moving.Begin();
    }

    private void Tick()
    {
        if (_job is not { } job) return;
        // The converter hands over its lines by the dozen; they run through one after another.
        int waiting = job.Log.Count - _shownLines;
        if (waiting != 0) Append(waiting < 0 ? job.Log.Count : Math.Max(1, waiting / 12));
        else if (job.IsOver) _timer.Stop();
        if (DateTime.UtcNow - _ticked > TimeSpan.FromMilliseconds(500)) ShowTime();
    }

    private void Append(int lines)
    {
        if (_job is not { } job) return;
        // The log drops its oldest lines once it is long.
        if (_shownLines > job.Log.Count) _shownLines = 0;
        bool atEnd = _scroll.VerticalOffset >= _scroll.ScrollableHeight - 24;
        _shownLines = Math.Min(job.Log.Count, _shownLines + lines);
        _log.Text = string.Join('\n', job.Log.Take(_shownLines));
        // Whoever scrolled up to read is left there.
        if (!atEnd) return;
        _scroll.UpdateLayout();
        _scroll.ChangeView(null, _scroll.ScrollableHeight, null, disableAnimation: true);
    }

    private string T(string key, params object?[] values) => _services.Language.T(key, values);

    private void ShowTime()
    {
        _ticked = DateTime.UtcNow;
        if (_job is not { StartedUtc: { } started } job) { _side.Text = string.Empty; return; }
        TimeSpan time = (job.EndedUtc ?? DateTime.UtcNow) - started;
        string spent = T("Plugins.TimeSpent", $"{(int)time.TotalMinutes}:{time.Seconds:00}");
        _side.Text = job.Percent is { } percent && !job.IsOver ? $"{percent}% · {spent}" : spent;
    }
}

using System.Numerics;
using System.Runtime.InteropServices;
using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;

namespace ModFolderCopier.WinUI;

/// <summary>One place on the wheel (OV-37): a starred Mod or an outfit of the shown character, or a preset of one Mod.</summary>
/// <param name="Current">In use already; choosing it changes nothing.</param>
/// <param name="Preset">One of the Mod's presets, on the wheel that has only those.</param>
/// <param name="Slots">The Mod's presets, which keeping still on it opens.</param>
internal sealed record OverlayWheelEntry(string Name, ShortcutModOption? Mod, OverlayOutfit? Outfit, bool Current, ModPersistentSlot? Preset = null, IReadOnlyList<ModPersistentSlot>? Slots = null)
{
    public int Presets => Slots?.Count ?? 0;
}

/// <summary>The wheel's texts in the app's language.</summary>
/// <param name="Presets">Says that keeping still on a Mod opens its presets, and how many.</param>
/// <param name="Rest">What letting go does before the pointer moved, with a note; null when it only cancels.</param>
/// <param name="CancelNote">What staying in the middle does; empty for nothing.</param>
internal sealed record OverlayWheelTexts(string Title, string Cancel, string Current, string Outfit, string Empty, Func<int, string> Presets,
    (string Name, string Note)? Rest = null, string CancelNote = "");

/// <summary>
/// The wheel shown while its hotkey is held (OV-37). It only shows: the mouse goes through it to the game, it never gets the
/// keyboard, and what is chosen is decided by <see cref="OverlayWheelSession"/>. Its movements only accompany that: what is
/// chosen counts at once, however fast the mouse is.
/// </summary>
internal sealed class OverlayWheelWindow : Window
{
    /// <summary>The sign for a picture that is not there.</summary>
    public static readonly string PictureGlyph = ((char)0xE8B9).ToString();

    private const double PictureHeight = 48, CardMargin = 6, Middle = OverlayWheel.Size / 2, EmptyWidth = 364;
    private const int LeaveTime = 120, ChangeTime = 170;
    private readonly OverlayWheelDrawing drawing;
    private readonly bool animate;
    private readonly double pixelsPerDip;
    private readonly Func<OverlayWheelEntry, Task<ImageSource?>> picture;
    private readonly Func<ModPersistentSlot, Task<ImageSource?>> presetPicture;
    // Read once while the key is held: back from the presets the pictures are there at once.
    private readonly Dictionary<object, Task<ImageSource?>> pictures = new(ReferenceEqualityComparer.Instance), smallPictures = new(ReferenceEqualityComparer.Instance);
    private readonly Canvas wheel, levels = new();
    private readonly StackPanel words;
    private readonly TextBlock name, note;
    private readonly Microsoft.UI.Xaml.Shapes.Path rim;
    private readonly ArcSegment rimArc;
    private Level level;
    private int chosen = -1;
    private bool resting = true;
    private bool opened, closed, leaving;

    // The entries of one level, the Mods or one Mod's presets, with all that belongs to them.
    private sealed record Level(IReadOnlyList<OverlayWheelEntry> Entries, OverlayWheelTexts Texts)
    {
        // Under the cards: what divides the disc, the light and the small pictures.
        public Canvas Ground { get; } = new();
        public Canvas All { get; } = new();
        public List<WheelCard> Cards { get; } = [];
        // The light turns to what is chosen; so far it went this many degrees.
        public UIElement? Light { get; set; }
        public Canvas? Turning { get; set; }
        public double Turn { get; set; }
    }

    // What shows that an entry is chosen, its text, and its presets' small pictures with how far each then moves.
    private sealed record WheelCard(Grid Card, List<UIElement> Lit, TextBlock Label, Vector3 Place, IReadOnlyList<(UIElement Picture, Vector3 Moves)> Stack);

    /// <param name="drawing">The wheel's parts in the overlay's style.</param>
    /// <param name="animate">It opens, changes and closes softly instead of at once.</param>
    /// <param name="picture">The entry's picture, or null when it has none.</param>
    /// <param name="presetPicture">A preset's small picture, or null when it has none.</param>
    public OverlayWheelWindow(IReadOnlyList<OverlayWheelEntry> entries, OverlayWheelTexts texts, OverlayWheelDrawing drawing, ElementTheme theme, bool animate,
        Func<OverlayWheelEntry, Task<ImageSource?>> picture, Func<ModPersistentSlot, Task<ImageSource?>> presetPicture, WindowRect bounds)
    {
        this.drawing = drawing;
        this.animate = animate;
        this.picture = picture;
        this.presetPicture = presetPicture;
        pixelsPerDip = bounds.Width / OverlayWheel.Size;
        Closed += (_, _) => closed = true;
        // Not the overlay's "IMM · " prefix, which finds the overlay in window lists.
        Title = texts.Title + " · IMM";
        Brush text = drawing.Text;
        bool empty = entries.Count == 0;
        wheel = new Canvas { Width = OverlayWheel.Size, Height = OverlayWheel.Size, RequestedTheme = theme, CenterPoint = new Vector3((float)Middle, (float)Middle, 0) };
        foreach (UIElement part in drawing.Disc(empty)) wheel.Children.Add(part);
        wheel.Children.Add(levels);
        level = Build(entries, texts);
        levels.Children.Add(level.All);
        name = new TextBlock
        {
            FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 3, TextAlignment = TextAlignment.Center
        };
        AutomationProperties.SetAutomationId(name, "OverlayWheelChoice");
        note = new TextBlock { FontSize = 11, Foreground = text, Opacity = .8, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextAlignment = TextAlignment.Center };
        AutomationProperties.SetAutomationId(note, "OverlayWheelNote");
        words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Margin = new Thickness(12, 4, 12, 4) };
        words.Children.Add(name);
        words.Children.Add(note);
        const double Side = 2 * OverlayWheel.DeadZone;
        // An empty wheel has more width for its text.
        double width = empty ? EmptyWidth : Side;
        Border hub = drawing.Hub(width, Side, round: !empty);
        hub.Child = words;
        Canvas.SetLeft(hub, Middle - width / 2);
        Canvas.SetTop(hub, Middle - Side / 2);
        wheel.Children.Add(hub);
        foreach (UIElement part in drawing.OverHub(empty)) wheel.Children.Add(part);
        (rim, rimArc) = drawing.Timer();
        wheel.Children.Add(rim);
        // On a display lower than the wheel it is drawn smaller. The window itself is dark in every theme: under a light one
        // the system fills it with white first, and only black leaves what is around the circle to the game.
        Content = new Viewbox { Child = wheel, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, RequestedTheme = ElementTheme.Dark };
        ShowChoice();
        if (animate)
        {
            wheel.Opacity = 0;
            wheel.Loaded += (_, _) => Open();
            _ = OpenLateAsync();
        }

        nint handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ShortcutOverlayWindow.MakeTransparent(this, handle);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
            presenter.SetBorderAndTitleBar(false, false);
        }
        // The presenter leaves the frame of a dialog, which the system draws as a white square around the wheel.
        SetWindowLongPtr(handle, -16, GetWindowLongPtr(handle, -16) & ~(nint)0x00C40000);
        // A tool window, never activated, that the mouse goes through (transparent and layered, fully opaque).
        SetWindowLongPtr(handle, -20, GetWindowLongPtr(handle, -20) | (nint)(0x80 | 0x20 | 0x80000 | 0x08000000));
        SetLayeredWindowAttributes(handle, 0, 255, 2);
        SetWindowPos(handle, 0, 0, 0, 0, 0, 0x0037); // Only the new styles: no move, size, order or activation.
        var place = new RectInt32(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        AppWindow.MoveAndResize(place);
        // Coming onto a display with another scale, the system resized it on its way.
        if (AppWindow.Size.Width != place.Width || AppWindow.Size.Height != place.Height) AppWindow.MoveAndResize(place);
        AppWindow.Show(false);
    }

    private Level Build(IReadOnlyList<OverlayWheelEntry> entries, OverlayWheelTexts texts)
    {
        var built = new Level(entries, texts);
        built.All.Children.Add(built.Ground);
        foreach (UIElement part in drawing.Divisions(entries.Count)) built.Ground.Children.Add(part);
        if (drawing.Sector(entries.Count) is { } light)
        {
            // Turned from outside, so that lighting up and turning are apart.
            built.Light = light;
            built.Turning = new Canvas { CenterPoint = wheel.CenterPoint, Children = { light } };
            if (animate) light.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(90) };
            built.Ground.Children.Add(built.Turning);
        }
        for (int index = 0; index < entries.Count; index++)
        {
            WheelCard card = Card(built, index);
            Canvas.SetLeft(card.Card, WholePixels(Middle + card.Place.X - OverlayWheel.EntryWidth / 2));
            Canvas.SetTop(card.Card, WholePixels(Middle + card.Place.Y - OverlayWheel.EntryHeight / 2));
            built.All.Children.Add(card.Card);
            built.Cards.Add(card);
        }
        return built;
    }

    /// <summary>Marks the entry that letting go would use, -1 for none.</summary>
    /// <param name="resting">The pointer has not moved since these entries were shown.</param>
    public void Choose(int index, bool resting)
    {
        if (closed || leaving || (index == chosen && resting == this.resting)) return;
        this.resting = resting;
        if (index != chosen)
        {
            Mark(chosen, false);
            Turn(index);
            chosen = index;
            Mark(chosen, true);
        }
        ShowChoice();
        if (animate) Fade(words, .25, 1, 130);
    }

    /// <summary>How much of the time is over after which keeping still goes a level on, 0 to 1; shown around the middle.</summary>
    public void ShowStay(double share)
    {
        if (closed || leaving) return;
        Visibility shown = share > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (share > 0) OverlayWheelDrawing.Fill(rimArc, share);
        if (rim.Visibility != shown) rim.Visibility = shown;
    }

    /// <summary>Other entries take the place of these.</summary>
    /// <param name="deeper">From a Mod to its presets, which come out of the middle, where the Mod goes; else back.</param>
    public void GoTo(IReadOnlyList<OverlayWheelEntry> entries, OverlayWheelTexts texts, bool deeper)
    {
        if (closed || leaving) return;
        ShowStay(0);
        (Level old, int from) = (level, chosen);
        (chosen, resting) = (-1, true);
        level = Build(entries, texts);
        levels.Children.Add(level.All);
        ShowChoice();
        if (!animate)
        {
            levels.Children.Remove(old.All);
            return;
        }
        // On its way out it is nothing to read any more.
        foreach (WheelCard card in old.Cards) AutomationProperties.SetAutomationId(card.Label, string.Empty);
        Fade(old.Ground, 1, 0, 110);
        for (int index = 0; index < old.Cards.Count; index++)
        {
            WheelCard card = old.Cards[index];
            bool inwards = !deeper || index == from;
            Move(card.Card, nameof(UIElement.Translation), null, card.Place * (inwards ? deeper ? -1 : -.5f : .16f), ChangeTime);
            if (deeper && index == from) Move(card.Card, nameof(UIElement.Scale), null, new Vector3(.55f, .55f, 1), ChangeTime);
            Fade(card.Card, 1, 0, inwards ? ChangeTime : 110);
        }
        Fade(words, 0, 1, 200);
        Arrive(level, deeper ? -.6f : .16f, 60, 14);
        _ = RemoveAsync(old);
    }

    private async Task RemoveAsync(Level old)
    {
        await Task.Delay(ChangeTime + 40);
        if (!closed) levels.Children.Remove(old.All);
    }

    /// <summary>The key was let go on this entry, -1 for none: it answers while the wheel closes.</summary>
    public void Confirm(int index)
    {
        if (animate && !closed && index >= 0) Pulse(level.Cards[index].Card, 1.12f, 2 * LeaveTime);
    }

    /// <summary>Closes it, softly where it moves at all; nobody has to wait for that.</summary>
    public async void Leave()
    {
        if (closed || leaving) return;
        leaving = true;
        try
        {
            if (!animate) return;
            Fade(wheel, null, 0, LeaveTime);
            Move(wheel, nameof(UIElement.Scale), null, new Vector3(.97f, .97f, 1), LeaveTime);
            await Task.Delay(LeaveTime + 15);
        }
        catch (Exception ex) { AppLog.LogApplicationIssue("Wheel fade-out", ex); }
        // Whatever became of its last movement, it does not stay over the game.
        finally { if (!closed) Close(); }
    }

    // Seen in any case, also should the system not tell that it is loaded.
    private async Task OpenLateAsync()
    {
        await Task.Delay(300);
        Open();
    }

    private void Open()
    {
        // After a very short press it may be on its way out already.
        if (opened || closed || leaving) return;
        opened = true;
        Fade(wheel, 0, 1, 110);
        Move(wheel, nameof(UIElement.Scale), new Vector3(.94f, .94f, 1), Vector3.One, 160);
        Arrive(level, -.22f, 0, 9);
    }

    // The cards come to their places one after the other, clockwise, from closer to the middle or from outside.
    private void Arrive(Level arriving, float from, int delay, int apart)
    {
        Fade(arriving.Ground, 0, 1, 170, delay);
        for (int index = 0; index < arriving.Cards.Count; index++)
        {
            WheelCard card = arriving.Cards[index];
            Fade(card.Card, 0, 1, 130, delay + index * apart);
            Move(card.Card, nameof(UIElement.Translation), card.Place * from, Vector3.Zero, 210, delay + index * apart);
        }
    }

    private void Mark(int index, bool on)
    {
        if (index < 0) return;
        WheelCard card = level.Cards[index];
        foreach (UIElement part in card.Lit) part.Opacity = on ? 1 : 0;
        card.Label.Foreground = on ? drawing.ChosenText : drawing.Text;
        foreach ((UIElement small, Vector3 moves) in card.Stack)
        {
            Vector3 to = on ? moves : Vector3.Zero;
            if (animate) Move(small, nameof(UIElement.Translation), null, to, 140);
            else small.Translation = to;
        }
        if (on && animate) Pulse(card.Card, 1.05f, 190);
    }

    // The light goes the short way round to the entry. After nothing was chosen it only lights up there.
    private void Turn(int index)
    {
        if (level.Light is not { } light || level.Turning is not { } turning) return;
        light.Opacity = index < 0 ? 0 : 1;
        if (index < 0) return;
        double turn = 360.0 * index / level.Entries.Count - level.Turn;
        level.Turn += ((turn % 360) + 540) % 360 - 180;
        if (!animate)
        {
            turning.Rotation = (float)level.Turn;
            return;
        }
        ScalarKeyFrameAnimation turns = Compositor.CreateScalarKeyFrameAnimation();
        turns.Target = nameof(UIElement.Rotation);
        turns.InsertKeyFrame(1, (float)level.Turn, Ease());
        turns.Duration = TimeSpan.FromMilliseconds(chosen < 0 ? 1 : 150);
        turning.StartAnimation(turns);
    }

    private CompositionEasingFunction Ease() => Compositor.CreateCubicBezierEasingFunction(new Vector2(.2f, .8f), new Vector2(.3f, 1));

    // Larger for a moment; it ends in its own size, in which its text is sharp.
    private void Pulse(UIElement part, float size, int milliseconds)
    {
        Vector3KeyFrameAnimation pulse = Compositor.CreateVector3KeyFrameAnimation();
        pulse.Target = nameof(UIElement.Scale);
        pulse.InsertKeyFrame(.4f, new Vector3(size, size, 1), Ease());
        pulse.InsertKeyFrame(1, Vector3.One, Ease());
        pulse.Duration = TimeSpan.FromMilliseconds(milliseconds);
        part.StartAnimation(pulse);
    }

    private void Move(UIElement part, string property, Vector3? from, Vector3 to, int milliseconds, int delay = 0)
    {
        Vector3KeyFrameAnimation move = Compositor.CreateVector3KeyFrameAnimation();
        move.Target = property;
        if (from is { } start) move.InsertKeyFrame(0, start);
        move.InsertKeyFrame(1, to, Ease());
        move.Duration = TimeSpan.FromMilliseconds(milliseconds);
        move.DelayTime = TimeSpan.FromMilliseconds(delay);
        move.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        part.StartAnimation(move);
    }

    private static void Fade(UIElement part, double? from, double to, int milliseconds, int delay = 0)
    {
        if (from is { } start) part.Opacity = start;
        var fade = new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(milliseconds), BeginTime = TimeSpan.FromMilliseconds(delay) };
        Storyboard.SetTarget(fade, part);
        Storyboard.SetTargetProperty(fade, nameof(UIElement.Opacity));
        new Storyboard { Children = { fade } }.Begin();
    }

    private void ShowChoice()
    {
        OverlayWheelTexts texts = level.Texts;
        OverlayWheelEntry? entry = chosen >= 0 ? level.Entries[chosen] : null;
        if (entry is null)
        {
            (name.Text, note.Text) = resting && texts.Rest is { } rest ? rest
                : level.Entries.Count == 0 ? (texts.Empty, string.Empty) : (texts.Cancel, texts.CancelNote);
        }
        else
        {
            name.Text = entry.Name;
            string use = entry.Current ? texts.Current : entry.Outfit is not null ? texts.Outfit : string.Empty;
            note.Text = entry.Presets == 0 ? use : use.Length == 0 ? texts.Presets(entry.Presets) : use + "\n" + texts.Presets(entry.Presets);
        }
        note.Visibility = note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private WheelCard Card(Level built, int index)
    {
        (OverlayWheelEntry entry, int count) = (built.Entries[index], built.Entries.Count);
        Brush text = drawing.Text;
        var frame = new Border
        {
            Height = PictureHeight, CornerRadius = drawing.PictureCorner,
            Child = new FontIcon { Glyph = entry.Outfit is null ? PictureGlyph : ((char)0xE77B).ToString(), FontSize = 18, Foreground = text, Opacity = .55 }
        };
        var label = new TextBlock
        {
            // The sign, not a colour, says which one is in use: the text colour is the user's.
            // The arrow says that there is more behind it.
            Text = (entry.Current ? drawing.CurrentSign : string.Empty) + entry.Name + (entry.Presets > 0 ? " ›" : string.Empty), FontSize = 12, Foreground = text, TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(label, "OverlayWheelEntry");
        var content = new StackPanel { Spacing = 4, Margin = new Thickness(CardMargin) };
        content.Children.Add(frame);
        content.Children.Add(label);
        _ = ShowPictureAsync(frame, entry);
        (UIElement[] back, UIElement[] lit) = drawing.Card();
        var card = new Grid
        {
            Width = OverlayWheel.EntryWidth, Height = OverlayWheel.EntryHeight, CenterPoint = new Vector3((float)OverlayWheel.EntryWidth / 2, (float)OverlayWheel.EntryHeight / 2, 0)
        };
        foreach (UIElement part in back) card.Children.Add(part);
        foreach (UIElement part in lit)
        {
            part.Opacity = 0;
            card.Children.Add(part);
        }
        card.Children.Add(content);
        List<UIElement> all = [.. lit];
        if (drawing.Lit(index, count) is { } besides)
        {
            all.Add(besides);
            built.Ground.Children.Add(besides);
        }
        if (animate)
            foreach (UIElement part in all) part.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(90) };
        (double x, double y) = OverlayWheel.Place(index, count);
        return new WheelCard(card, all, label, new Vector3((float)x, (float)y, 0), Stack(built, index));
    }

    // The Mod's presets as small pictures outside its card, one over the other: as many as there are, or the rest as a number.
    private List<(UIElement Picture, Vector3 Moves)> Stack(Level built, int index)
    {
        OverlayWheelEntry entry = built.Entries[index];
        if (entry.Slots is not { Count: > 0 } presets) return [];
        (int pictures, int more) = OverlayWheel.Stack(presets.Count);
        int places = pictures + (more > 0 ? 1 : 0);
        string? current = entry.Current ? SlotService.CurrentPersistentSlot([.. presets])?.Id : null;
        var stack = new List<(UIElement, Vector3)>();
        // The first one lies on top.
        for (int place = places - 1; place >= 0; place--)
        {
            bool number = place == pictures;
            var content = new Grid();
            content.Children.Add(number ? new TextBlock { Text = "+" + more, FontSize = 10, Foreground = drawing.Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : new FontIcon { Glyph = PictureGlyph, FontSize = 9, Foreground = drawing.Text, Opacity = .6 });
            if (!number) _ = ShowSmallAsync(content, presets[place]);
            // The number stands for the one in use as well.
            bool used = current is not null && (number ? presets.Skip(pictures).Any(preset => preset.Id == current) : presets[place].Id == current);
            Border small = drawing.Small(used, content);
            (double x, double y) = OverlayWheel.StackPlace(index, built.Entries.Count, place, places, OverlayWheel.StackStep);
            (double toX, double toY) = OverlayWheel.StackPlace(index, built.Entries.Count, place, places, OverlayWheel.StackChosenStep);
            Canvas.SetLeft(small, WholePixels(Middle + x - OverlayWheel.StackWidth / 2));
            Canvas.SetTop(small, WholePixels(Middle + y - OverlayWheel.StackHeight / 2));
            built.Ground.Children.Add(small);
            stack.Add((small, new Vector3((float)WholePixels(toX - x), (float)WholePixels(toY - y), 0)));
        }
        return stack;
    }

    private static Task<ImageSource?> Once(Dictionary<object, Task<ImageSource?>> known, object key, Func<Task<ImageSource?>> read)
        => known.TryGetValue(key, out Task<ImageSource?>? reading) ? reading : known[key] = read();

    private async Task ShowSmallAsync(Grid content, ModPersistentSlot preset)
    {
        if (await Once(smallPictures, preset, () => presetPicture(preset)) is not { } source || closed) return;
        content.Children.Clear();
        content.Children.Add(new Image { Source = source, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
    }

    // The wheel is there at once; pictures come as they are read. A picture that cannot be read leaves the icon.
    private async Task ShowPictureAsync(Border frame, OverlayWheelEntry entry)
    {
        if (await Once(pictures, (object?)entry.Preset ?? entry, () => picture(entry)) is not { } source || closed) return;
        var image = new Image { Source = source, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
        // The frame as wide as the picture, so that the picture has the frame's corners, and in whole pixels: scaled to a part
        // of one, its last line would be half transparent.
        void Fit()
        {
            if (source is not Microsoft.UI.Xaml.Media.Imaging.BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } bitmap) return;
            frame.HorizontalAlignment = HorizontalAlignment.Center;
            frame.Width = Math.Clamp(WholePixels(PictureHeight * bitmap.PixelWidth / bitmap.PixelHeight), 16, OverlayWheel.EntryWidth - 2 * CardMargin);
            image.Stretch = Stretch.UniformToFill;
        }
        image.ImageOpened += (_, _) => Fit();
        Fit();
        frame.Child = image;
    }

    // An edge between two pixels would be blurred.
    private double WholePixels(double dip) => Math.Round(dip * pixelsPerDip) / pixelsPerDip;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint hwnd, uint colorKey, byte alpha, uint flags);
}

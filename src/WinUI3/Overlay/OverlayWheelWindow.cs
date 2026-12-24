using System.Runtime.InteropServices;
using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace ModFolderCopier.WinUI;

/// <summary>One place on the wheel (OV-37): a starred Mod or an outfit of the shown character, or a preset of one Mod.</summary>
/// <param name="Current">In use already; choosing it changes nothing.</param>
/// <param name="Preset">One of the Mod's presets, on the wheel that has only those.</param>
/// <param name="Presets">How many presets staying on the Mod opens; 0 for none.</param>
internal sealed record OverlayWheelEntry(string Name, ShortcutModOption? Mod, OverlayOutfit? Outfit, bool Current, ModPersistentSlot? Preset = null, int Presets = 0);

/// <summary>The wheel's texts in the app's language.</summary>
/// <param name="Presets">Says that staying on a Mod opens its presets, and how many.</param>
/// <param name="Rest">What letting go does before the pointer moved, with a note; null when it only cancels.</param>
/// <param name="CancelNote">What staying in the middle does; empty for nothing.</param>
internal sealed record OverlayWheelTexts(string Title, string Cancel, string Current, string Outfit, string Empty, Func<int, string> Presets,
    (string Name, string Note)? Rest = null, string CancelNote = "");

/// <summary>
/// The wheel shown while its hotkey is held (OV-37). It only shows: the mouse goes through it to the game, it never gets the
/// keyboard, and what is chosen is decided by <see cref="OverlayWheelSession"/>.
/// </summary>
internal sealed class OverlayWheelWindow : Window
{
    private const double PictureHeight = 48, CardMargin = 6;
    private readonly IReadOnlyList<OverlayWheelEntry> entries;
    private readonly OverlayWheelTexts texts;
    private readonly OverlayWheelDrawing drawing;
    private readonly bool animate;
    private readonly double pixelsPerDip;
    // What shows that an entry is chosen, and its text.
    private readonly List<(List<UIElement> Lit, TextBlock Label)> marks = [];
    private readonly TextBlock name, note;
    private int chosen = -1;
    private bool resting = true;
    private bool closed;

    /// <param name="drawing">The wheel's parts in the overlay's style.</param>
    /// <param name="animate">What is chosen lights up softly instead of at once.</param>
    /// <param name="picture">The entry's picture, or null when it has none.</param>
    public OverlayWheelWindow(IReadOnlyList<OverlayWheelEntry> entries, OverlayWheelTexts texts, OverlayWheelDrawing drawing, ElementTheme theme, bool animate,
        Func<OverlayWheelEntry, Task<ImageSource?>> picture, WindowRect bounds)
    {
        this.entries = entries;
        this.texts = texts;
        this.drawing = drawing;
        this.animate = animate;
        pixelsPerDip = bounds.Width / OverlayWheel.Size;
        Closed += (_, _) => closed = true;
        // Not the overlay's "IMM · " prefix, which finds the overlay in window lists.
        Title = texts.Title + " · IMM";
        Brush text = drawing.Text;
        var canvas = new Canvas { Width = OverlayWheel.Size, Height = OverlayWheel.Size, RequestedTheme = theme };
        foreach (UIElement part in drawing.Disc(entries.Count)) canvas.Children.Add(part);
        // Every direction's light lies under every card.
        UIElement?[] sectors = [.. Enumerable.Range(0, entries.Count).Select(index => drawing.Sector(index, entries.Count))];
        foreach (UIElement sector in sectors.OfType<UIElement>()) canvas.Children.Add(sector);
        for (int index = 0; index < entries.Count; index++)
        {
            Grid card = Card(entries[index], sectors[index], picture);
            (double x, double y) = OverlayWheel.Place(index, entries.Count);
            Canvas.SetLeft(card, WholePixels(OverlayWheel.Size / 2 + x - OverlayWheel.EntryWidth / 2));
            Canvas.SetTop(card, WholePixels(OverlayWheel.Size / 2 + y - OverlayWheel.EntryHeight / 2));
            canvas.Children.Add(card);
        }
        name = new TextBlock
        {
            FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 3, TextAlignment = TextAlignment.Center
        };
        AutomationProperties.SetAutomationId(name, "OverlayWheelChoice");
        note = new TextBlock { FontSize = 11, Foreground = text, Opacity = .8, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextAlignment = TextAlignment.Center };
        AutomationProperties.SetAutomationId(note, "OverlayWheelNote");
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Margin = new Thickness(12, 4, 12, 4) };
        middle.Children.Add(name);
        middle.Children.Add(note);
        const double Side = 2 * OverlayWheel.DeadZone;
        // An empty wheel has the whole width for its text.
        double width = entries.Count > 0 ? Side : OverlayWheel.Size * .7;
        Border hub = drawing.Hub(width, Side, round: entries.Count > 0);
        hub.Child = middle;
        Canvas.SetLeft(hub, (OverlayWheel.Size - width) / 2);
        Canvas.SetTop(hub, (OverlayWheel.Size - Side) / 2);
        canvas.Children.Add(hub);
        foreach (UIElement part in drawing.OverHub(entries.Count)) canvas.Children.Add(part);
        // On a display lower than the wheel it is drawn smaller. The window itself is dark in every theme: under a light one
        // the system fills it with white first, and only black leaves what is around the circle to the game.
        Content = new Viewbox { Child = canvas, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, RequestedTheme = ElementTheme.Dark };
        ShowChoice();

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

    /// <summary>Marks the entry that letting go would use, -1 for none.</summary>
    /// <param name="resting">The pointer has not moved since the wheel opened.</param>
    public void Choose(int index, bool resting)
    {
        if (closed || (index == chosen && resting == this.resting)) return;
        this.resting = resting;
        Mark(chosen, false);
        chosen = index;
        Mark(chosen, true);
        ShowChoice();
    }

    private void Mark(int index, bool on)
    {
        if (index < 0) return;
        foreach (UIElement part in marks[index].Lit) part.Opacity = on ? 1 : 0;
        marks[index].Label.Foreground = on ? drawing.ChosenText : drawing.Text;
    }

    private void ShowChoice()
    {
        OverlayWheelEntry? entry = chosen >= 0 ? entries[chosen] : null;
        if (entry is null)
        {
            (name.Text, note.Text) = resting && texts.Rest is { } rest ? rest
                : entries.Count == 0 ? (texts.Empty, string.Empty) : (texts.Cancel, texts.CancelNote);
        }
        else
        {
            name.Text = entry.Name;
            string use = entry.Current ? texts.Current : entry.Outfit is not null ? texts.Outfit : string.Empty;
            note.Text = entry.Presets == 0 ? use : use.Length == 0 ? texts.Presets(entry.Presets) : use + "\n" + texts.Presets(entry.Presets);
        }
        note.Visibility = note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Grid Card(OverlayWheelEntry entry, UIElement? sector, Func<OverlayWheelEntry, Task<ImageSource?>> picture)
    {
        Brush text = drawing.Text;
        var frame = new Border
        {
            Height = PictureHeight, CornerRadius = drawing.PictureCorner,
            Child = new FontIcon { Glyph = ((char)(entry.Outfit is null ? 0xE8B9 : 0xE77B)).ToString(), FontSize = 18, Foreground = text, Opacity = .55 }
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
        _ = ShowPictureAsync(frame, entry, picture);
        (UIElement[] back, UIElement[] lit) = drawing.Card();
        var card = new Grid { Width = OverlayWheel.EntryWidth, Height = OverlayWheel.EntryHeight };
        foreach (UIElement part in back) card.Children.Add(part);
        foreach (UIElement part in lit)
        {
            part.Opacity = 0;
            card.Children.Add(part);
        }
        card.Children.Add(content);
        List<UIElement> all = sector is null ? [.. lit] : [.. lit, sector];
        if (animate)
            foreach (UIElement part in all) part.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(90) };
        marks.Add((all, label));
        return card;
    }

    // The wheel is there at once; pictures come as they are read. A picture that cannot be read leaves the icon.
    private async Task ShowPictureAsync(Border frame, OverlayWheelEntry entry, Func<OverlayWheelEntry, Task<ImageSource?>> picture)
    {
        if (await picture(entry) is not { } source || closed) return;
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

using System.Runtime.InteropServices;
using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.UI;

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

/// <summary>The wheel's colours, those of the overlay.</summary>
internal sealed record OverlayWheelColors(ElementTheme Theme, Color Background, Color Element, Color Text);

/// <summary>
/// The wheel shown while its hotkey is held (OV-37). It only shows: the mouse goes through it to the game, it never gets the
/// keyboard, and what is chosen is decided by <see cref="OverlayWheelSession"/>.
/// </summary>
internal sealed class OverlayWheelWindow : Window
{
    private const double PictureHeight = 50;
    private readonly IReadOnlyList<OverlayWheelEntry> entries;
    private readonly OverlayWheelTexts texts;
    private readonly List<Border> cards = [];
    private readonly TextBlock name, note;
    private readonly Brush accent = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
    private readonly Brush plain = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
    private int chosen = -1;
    private bool resting = true;
    private bool closed;

    /// <param name="picture">The entry's picture, or null when it has none.</param>
    public OverlayWheelWindow(IReadOnlyList<OverlayWheelEntry> entries, OverlayWheelTexts texts, OverlayWheelColors colors,
        Func<OverlayWheelEntry, Task<ImageSource?>> picture, WindowRect bounds)
    {
        this.entries = entries;
        this.texts = texts;
        Closed += (_, _) => closed = true;
        // Not the overlay's "IMM · " prefix, which finds the overlay in window lists.
        Title = texts.Title + " · IMM";
        var text = new SolidColorBrush(colors.Text);
        var canvas = new Canvas { Width = OverlayWheel.Size, Height = OverlayWheel.Size, RequestedTheme = colors.Theme };
        canvas.Children.Add(new Ellipse
        {
            Width = OverlayWheel.Size, Height = OverlayWheel.Size, Fill = new SolidColorBrush(Color.FromArgb(225, colors.Background.R, colors.Background.G, colors.Background.B))
        });
        for (int index = 0; index < entries.Count; index++)
        {
            Border card = Card(entries[index], colors, text, picture);
            (double x, double y) = OverlayWheel.Place(index, entries.Count);
            Canvas.SetLeft(card, OverlayWheel.Size / 2 + x - OverlayWheel.EntryWidth / 2);
            Canvas.SetTop(card, OverlayWheel.Size / 2 + y - OverlayWheel.EntryHeight / 2);
            cards.Add(card);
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
        var hub = new Border
        {
            Width = width, Height = Side, CornerRadius = new CornerRadius(entries.Count > 0 ? Side / 2 : 8), Background = new SolidColorBrush(colors.Element), Child = middle
        };
        Canvas.SetLeft(hub, (OverlayWheel.Size - width) / 2);
        Canvas.SetTop(hub, (OverlayWheel.Size - Side) / 2);
        canvas.Children.Add(hub);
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
        if (chosen >= 0) cards[chosen].BorderBrush = plain;
        chosen = index;
        if (chosen >= 0) cards[chosen].BorderBrush = accent;
        ShowChoice();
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

    private Border Card(OverlayWheelEntry entry, OverlayWheelColors colors, Brush text, Func<OverlayWheelEntry, Task<ImageSource?>> picture)
    {
        var frame = new Border
        {
            Height = PictureHeight, CornerRadius = new CornerRadius(4),
            Child = new FontIcon { Glyph = ((char)(entry.Outfit is null ? 0xE8B9 : 0xE77B)).ToString(), FontSize = 18, Foreground = text, Opacity = .55 }
        };
        var label = new TextBlock
        {
            // The sign, not a colour, says which one is in use: the text colour is the user's.
            // The arrow says that there is more behind it.
            Text = (entry.Current ? "● " : string.Empty) + entry.Name + (entry.Presets > 0 ? " ›" : string.Empty), FontSize = 12, Foreground = text, TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(label, "OverlayWheelEntry");
        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(frame);
        content.Children.Add(label);
        _ = ShowPictureAsync(frame, entry, picture);
        return new Border
        {
            Width = OverlayWheel.EntryWidth, Height = OverlayWheel.EntryHeight, CornerRadius = new CornerRadius(8), Padding = new Thickness(4), BorderThickness = new Thickness(2),
            BorderBrush = plain, Background = new SolidColorBrush(colors.Element), Child = content
        };
    }

    // The wheel is there at once; pictures come as they are read. A picture that cannot be read leaves the icon.
    private async Task ShowPictureAsync(Border frame, OverlayWheelEntry entry, Func<OverlayWheelEntry, Task<ImageSource?>> picture)
    {
        if (await picture(entry) is { } source && !closed)
            frame.Child = new Image { Source = source, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint hwnd, uint colorKey, byte alpha, uint flags);
}

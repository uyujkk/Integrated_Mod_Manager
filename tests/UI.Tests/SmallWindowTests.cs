using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace IntegratedModManager.UI.Tests;

// A window snapped to a quarter of a small screen, about 670 x 530: every control on the pages' bars stays inside the
// window and beside its neighbours, in each language.
public sealed class SmallWindowTests
{
    private static readonly ControlType[] Controls =
        [ControlType.Button, ControlType.SplitButton, ControlType.ComboBox, ControlType.Edit, ControlType.TabItem, ControlType.RadioButton, ControlType.CheckBox, ControlType.ListItem];

    private sealed record Control(string Name, Rectangle Box);

    // The controls on screen that hold no other one: a list item with buttons in it is left out for its buttons.
    private static List<Control> OnScreen(AutomationElement window)
    {
        var found = new List<Control>();
        bool Walk(AutomationElement element)
        {
            bool inner = false;
            foreach (AutomationElement child in element.FindAllChildren()) inner |= Walk(child);
            if (inner) return true;
            if (!Controls.Contains(element.Properties.ControlType.ValueOrDefault) || element.Properties.IsOffscreen.ValueOrDefault || element.Properties.BoundingRectangle.ValueOrDefault is not { Width: > 0, Height: > 0 } box) return false;
            found.Add(new($"{element.Properties.AutomationId.ValueOrDefault}'{element.Properties.Name.ValueOrDefault}'", box));
            return true;
        }
        Walk(window);
        return found;
    }

    private static IEnumerable<string> Problems(AutomationElement window)
    {
        Rectangle frame = window.BoundingRectangle;
        List<Control> controls = OnScreen(window);
        foreach (Control control in controls)
            if (control.Box.Right > frame.Right - 8 || control.Box.Left < frame.Left) yield return $"cut off: {control.Name} {control.Box}";
        for (int first = 0; first < controls.Count; first++)
            for (int second = first + 1; second < controls.Count; second++)
                if (Rectangle.Intersect(controls[first].Box, controls[second].Box) is { Width: > 2, Height: > 2 } both)
                    yield return $"overlap {both.Width}x{both.Height}: {controls[first].Name} {controls[first].Box} | {controls[second].Name} {controls[second].Box}";
    }

    [Theory]
    [InlineData("zh")]
    [InlineData("en")]
    [InlineData("ru-RU")]
    public void EveryPagesControls_StayInTheWindow_BesideEachOther(string language)
    {
        using AppSession app = OnlineTests.StartOnline(language: language);
        app.Resize(670, 530);
        var problems = new List<string>();
        foreach (string page in new[] { "OnlineNavButton", "DashboardNavButton", "RepositoryNavButton", "RepositoryViewPresets", "UpdatesNavButton", "ShortcutsNavButton", "SettingsNavButton" })
        {
            AppSession.Invoke(app.Find(page));
            Thread.Sleep(1500);
            app.Capture($"SmallWindow-{language}-{page}");
            problems.AddRange(Problems(app.MainWindow).Select(problem => page + ": " + problem));
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // The presets scroll: at the end, saving and restoring is there.
        AppSession.Invoke(app.Find("RepositoryNavButton"));
        Thread.Sleep(800);
        AutomationElement restore = app.Find("ApplyConfigurationProfileButton");
        AppSession.ScrollIntoView(restore);
        Thread.Sleep(600);
        app.Capture($"SmallWindow-{language}-presets-end");
        Assert.True(restore.BoundingRectangle is { Height: > 30 } button && button.Bottom <= app.MainWindow.BoundingRectangle.Bottom, "restoring is reached: " + restore.BoundingRectangle);
        OnlineTests.AssertNoErrorsBesidesSampleMode(app, allowMissingSamples: true);
    }
}

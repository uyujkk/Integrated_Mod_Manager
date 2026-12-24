namespace ModFolderCopier.WinUI;

/// <summary>
/// The Shortcuts overlay as the rest of the app sees it (stage J5): the page, the global hotkey and the window
/// open, hide and refresh it through this, never through the window that happens to own it.
/// </summary>
internal interface IShortcutOverlay
{
    /// <summary>Shown on screen (it may be hidden while still created).</summary>
    bool IsVisible { get; }

    /// <summary>Lets mouse clicks through to the game; only the global hotkey brings the mouse back.</summary>
    bool IsClickThrough { get; }

    /// <summary>Shows the overlay, creating it when needed.</summary>
    void Open();

    void Hide();

    /// <summary>Points at the overlay's parts one by one (shown once on its first open).</summary>
    void StartGuide();

    /// <summary>Points at one of the overlay's parts, by its name in the tour; false when it is not shown now.</summary>
    bool ShowPart(string part);

    /// <summary>What the global hotkey does: leave click-through first, else show or hide.</summary>
    void Toggle();

    /// <summary>Updates the overlay from the page's state; <paramref name="bindingsChanged"/> also rebuilds its bindings and slots.</summary>
    void Refresh(bool bindingsChanged = false);
}

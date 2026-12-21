# Shortcut Panel and Overlay

> For 4.8.6 (overlay layout since 4.8.2). [中文](../zh-CN/快捷键与浮窗.md) · [User guide](./User-Guide.md)

The Shortcuts page reads the `[Key…]` bindings in a Mod's INI files and sends the matching key to the game when you click a button, so you don't have to remember shortcuts or own a numeric keypad. The always-on-top overlay works over the game: switch Mods, save presets, hot-switch state slots, and follow the character currently on the field.

![Shortcuts page: the Mod, window and input cards, the status bar and two key-cap bindings](../../assets/screenshots/shortcut-panel-v4.8.6.png)

## Getting started

The page is one column of cards. At the top are the Mod, the target game window and the input switch, then a status bar and the Mod's key bindings, each key drawn as a key cap with its action, source section and conditions. Below them are cards you can open: **In-game overlay**, **Overlay appearance**, **State slots and presets**, **Character follow** and **Sending**. A closed card shows its current state in its header; the overlay's **Open** button sits in the header of **In-game overlay**.

1. Open Shortcuts in the left navigation and pick a Mod from the current repository.
2. Pick the target game window and turn on input. When the game is already running, the manager selects its window automatically (Endfield `Endfield.exe`, plus Genshin Impact, Star Rail and Zenless Zone Zero; the current repository's game comes first). Opening the overlay, or turning input on from it, looks again, so the game may start after the manager. Turning input on stays a manual step.
3. Click a key button to send it. Num5 sends numeric keypad 5, which is different from 5 on the number row.

**Endfield requires running the manager as administrator.** `Endfield.exe` always runs elevated, and Windows silently drops simulated keys sent to it from a non-elevated program. The manager detects this before sending and shows a notice; click "Restart manager as administrator" (one UAC prompt). While elevated, Windows blocks drag-and-drop from File Explorer into the manager, so use the file picker to import Mods.

## Overlay

<img src="../../assets/screenshots/shortcut-overlay-v4.8.6.png" width="320" alt="Overlay: the title bar with the status dot, the Mod name, the status icon, the ⋯ menu and close; the Mod, window and send switch; the state slots; two key caps; the Save preset button">

- Click **Open** in the header of **In-game overlay**, or use the global hotkey **Ctrl + Alt + K** (default). The hotkey can be changed or disabled on the same card. **✕** hides the overlay; its tooltip names the hotkey.
- The overlay never takes focus, so the game stays in the foreground after you click.
- The first time it opens, a tour points out each part of the overlay and marks it core or common; you can skip it and see it again from **Overlay tour** in the **⋯** menu or from the feature search (Ctrl+K). The overlay fades and scales slightly when it shows and hides, unless reduced motion is on or Windows animations are off (4.9.0).
- **Layout (4.8.2):**
  - **Title bar:** drag it to move the overlay. On the left a dot shows the state: green while keys are sent to the chosen window, amber when a window is chosen but sending is off, grey when no window is chosen. Then the current Mod's name, an icon for the last read or send result (a warning icon while no window is chosen; point at it or focus it to read the text, click it to pin the text open), the **⋯** menu and **✕**.
  - **Top:** the Mod (the same Mod as on the Shortcuts page), the target window with a refresh button, and the **Send** switch, which turns green when on. A Mod that is not enabled in the game is marked "not enabled": its keys are shown but cannot be sent, and the overlay says how to enable it. The compact view hides the window and the switch.
  - **Pages:** below the top, **Mods**, **Presets** and **Keys** show one at a time; the overlay opens on **Keys**. **Mods** shows the Mods of one character with their pictures (a placeholder where a Mod has none or it cannot be read), opening on the character of the Mod shown; pick another character in the list, or search a Mod name to find it under every character. Each Mod says whether it is enabled in the game, and the one you browse says so too; choosing one only shows its keys and slots, nothing is deployed. **Enable** or **Disable** changes the browsed Mod in the game folder with the main window's checks, backup and undo, in copy and in link mode. When there is something to know first (the character's other Mod it replaces, files or INI sections it shares with enabled Mods) the overlay lists it and waits for **Enable anyway** / **Disable anyway** or **Cancel**; cancelling writes nothing, and if a folder it would change is changed meanwhile, it stops before writing anything and asks you to check again. A folder of the Mod's name that IMM did not put there, or a link to somewhere else, is left to the main window. Disabling removes only IMM's copy or link, never the Mod in the repository. Only one change to the game folder runs at a time, whether it starts here, in the main window or from a preset. **Open folder** opens the browsed Mod's folder. The search box takes the keyboard only while you type in it (Enter or Esc gives it back to the game). **Presets** has the state slots, where the last slot switch stands, the repository's combination presets, and **Save preset ▾** with **Save combination preset** and **Save single-Mod preset**. Each combination preset shows its picture, how many Mods and values it holds and what applying it would enable and disable; one whose Mods are gone says how many (⚠), and only a preset whose Mods are exactly the enabled ones and that holds no values is marked current (●). Click one to list its Mods; this only previews, nothing is written. Applying a combination preset from the overlay comes later: its **Apply** is shown disabled, restore it in the main window's Mod workspace. **Keys** has the key bindings as key caps; click one to send it. Each page scrolls on its own and keeps its place while you look at another; switching pages keeps the Mod, the window and sending, also in the compact view.
  - **Bottom:** a failure that needs you (a preset that was not saved, a key that failed) is shown in full on every page until the next result.
  - **⋯ menu:** compact view, the text size of keys in compact view (12–20), click-through, background opacity, **Reload INI** and **Refresh the game**.
- **Size and place:** the height follows the content, up to the height you drag it to; drag the edges or a corner to resize it (at least 300 × 120). The size and place are remembered for each display and restored there; if that display is gone, the overlay opens at its default place on the game's display (on the main display when no game window is chosen). If a display is unplugged or a taskbar grows while the overlay is open or hidden, it moves back where its title bar and close button can be reached; an overlay that is fully on screen stays where you put it. Near a screen edge it snaps to it.
- The overlay follows the app's light or dark theme and uses the main window's controls.
- Background opacity is adjustable (10%–100%) and affects only the background; text stays fully opaque. Buttons and labels have their own backing, set separately (0%–100%, default 70%), so the overlay can be very transparent and text still has a colour behind it. Below 60% background opacity, text outside button captions also gets a thin shadow. The default text colour follows the theme; you can choose another one, and dark text gets a light backing and shadow.
- Optional, off by default: "Take a screenshot when saving a preset from the overlay" stores one small picture of the game with the preset. State slots then show it in the overlay, with a larger view on hover, and restore dialogs show how the preset looked when saved. The picture may show your UID, nickname or chat; it stays on this PC and is not added to diagnostic reports. An exclusive full-screen game usually gives a black picture, which is not kept. With slot switching on, click a slot, then "Frame character": the overlay becomes an empty frame that you move and resize around the character before choosing Capture, and the picture goes to that slot. The frame can lock its size and be set as the default area: saving a single-Mod preset then captures that area, until you clear it on the Shortcuts page. "Pick by picture" moves the overlay to the middle of the screen and lists the pictures of the current Mod's slots in a row; choose one to switch to its slot. A separate switch shows overlay slots as text only. With **Show overlay state slots as text only** off, the overlay shows 150×200 slot pictures directly and a click switches; the overlay then widens to at least 580 (toward the middle of the screen), a width that is never saved. From 4.9.0, new preset pictures are saved at 1280 pixels on the long side; older pictures get sharper only when you frame them again.
- When saving a state slot, the Mod menu's open state, page and position are left out by default; the main window lists them so you can keep any. The Shortcuts page can also change the loader's auto-save interval, with a backup of d3dx.ini.
- "Clear", "Balanced" and "Minimal" under **Overlay appearance** set the background, backing and compact view in one click. "Compact" in the overlay's ⋯ menu keeps only the Mod, the pages and what they show (without Save preset). "Click through" in the same menu leaves the overlay visible but ignores the mouse; press the overlay show/hide hotkey to restore it. It needs that hotkey to be on. In the main window, "Set preview" on a selected state slot or combination preset captures the game, uses an image file, or clears the picture.
- "Automatic contrast" (off by default, Windows 10 2004 or later): with a background under 60%, the overlay looks at the scene behind it every 1.5 seconds and switches to dark or light text. The colour you chose is still what is saved; the overlay itself is left out of what it looks at.
- Available in the overlay:
  - **Switch Mod**: lists the enabled Mods (deployed to the loader's Mods folder); the Shortcuts page's Mod is shown even when it is not enabled, marked as such.
  - **Target window and Send**: choose the window in the overlay (refresh lists the windows again) and pause or resume sending with the switch.
  - **Refresh the game** (⋯ menu): sends the loader's reload key, `reload_config` in `[Hunting]` of the `d3dx.ini` beside `d3dx_user.ini` (normally F10), so the game reads the Mods and their values again; the loader saves its values to `d3dx_user.ini` first. It goes only to the chosen game window while **Send** is on. When `d3dx.ini` has no such key, names one the overlay cannot send (a mouse button, for example), no window is armed or the window has gone, nothing is sent and the status says which key to press in game yourself.
  - **Reload INI** (⋯ menu): rereads deployed Mods, the current bindings and state slots in the app; it sends nothing to the game. Successful enable, disable, link switch or combination restore also refreshes the overlay; a replaced current Mod follows its replacement, and a disabled one with no replacement has its old buttons cleared.
  - **Save preset ▾ → Save combination preset**: saves the enabled Mods and the values in `d3dx_user.ini` as a combination preset. It sends F10 first and waits for a changed, stable loader file (two matching reads); if the file does not change within five seconds, the overlay asks whether to save from the existing file (usually nothing changed since the loader last saved) or cancel. F10 briefly reloads the scene. Without a `d3dx_user.ini`, only the Mod combination is saved.
  - **Save preset ▾ → Save single-Mod preset**: enter a name in the overlay. Only the Mod selected when you clicked is saved, as one of its state slots; blank names and names that Mod already uses are rejected, and Cancel saves nothing. The overlay takes keyboard focus while you type, then gives it back to the game. After naming it, saving sends F10 and waits for a changed, stable loader file; without a change within five seconds you choose between the existing file and cancelling, as above. Saving never changes file attributes and waits for an active hot apply to finish. Undeployed Mods, missing values and save failures are reported in the overlay.
  - If F10 can't be sent before saving (no window chosen, input off, or not enough permission), you can cancel to set it up, or explicitly read the existing file, which may hold old values.
  - **Hot switching state slots (off by default)**:
    - Turn on "Switch state slots in the overlay" in the **In-game overlay** module, and the overlay lists the current Mod's state slots; ● marks the current one.
    - The overlay says what is missing: with no Mod chosen, choose one; with no slots for the Mod, save one with **Save preset ▾ → Save single-Mod preset**; with slots saved and switching off, **Turn on slot switching** turns on the same setting in one click. Turning it on only lists the slots: nothing is written and F10 is not sent until you click one.
    - Clicking a slot writes its values into `d3dx_user.ini` and sends **F10** to the chosen game window.
    - For a few seconds around F10 the manager keeps `d3dx_user.ini` read-only, so the loader's reload cannot overwrite it with the old in-memory values.
    - It needs the game window chosen and sending on. The file is backed up before writing.
    - A bar below the slots, also in the compact view, shows each step: **Preparing**, **Written**, **Reload requested**, then **Check in game** or **Failed** with the reason. The loader reports nothing back, so even a clean run only asks you to check in game. If only F10 failed to go out, **Send F10 again** sends it without deploying or writing again; any other failure needs the slot clicked again. Close the bar once read.
- When restoring a state slot or a whole `d3dx_user.ini` snapshot in the main window, you can also check "The game is running: send F10 to the game window after writing" instead of closing the game.
- Hot apply relies on the loader re-reading `d3dx_user.ini` on F10 (the 3DMigoto/XXMI default). If F10 does not arrive, the loader overwrites the written values when the game exits; the status line says so.
- More on [state slots](./State-Slots.md) and [combination presets](./Combination-Presets.md).
- Restoring combination presets, repository settings, online downloads and other actions that need the game closed or several confirmations stay in the main window.

The overlay supports windowed and borderless full-screen modes; whether it shows over exclusive full screen depends on the game.

## Recognising the active character

> 4.9.0 improves this feature and makes it available in the overlay. It has not been checked in a real game yet, and results may differ with the game's interface and resolution.

1. Pick the game window and click **Select HUD region** (in the **Character follow** module of the Shortcuts page). Drag a box around the name or portrait that **changes only with the active character**, not a list that always shows the whole team.
2. When the box holds the **name**, you can turn recognition on right away: Windows' own text recognition reads the name and compares it with the character folder names and the catalog's names and aliases (nothing goes online and nothing is installed).
3. When the box holds a **portrait**, or the name is not read reliably, save reference pictures: switch to the character in the game, choose its Mod in the overlay or on the Shortcuts page, and click **Remember character** in the overlay or **Save character reference** on the Shortcuts page. Each character keeps up to 6 references and the closest one counts, so you can save one in each kind of scene.
4. Turn on **Recognise character** in the overlay or the switch in the **Character follow** header (they stay in step).

Every 0.7 seconds only the chosen region is captured (through DXGI Desktop Duplication when possible, which copies just that region from the graphics card). It is first compared with the references, which needs 85 % similarity and a 3 % lead over the next character; without a confident match the text is read. The same result three times in a row switches to that character's Mod; nothing switches while the game is not in front or the result is unclear. Selecting a Mod by hand pauses recognition.

- The status line shows the character recognised and why (the similarity or the name read).
- When character names are Chinese but Windows has no Chinese text recognition, the status line says how to add Chinese under Settings → Time & language → Language & region.
- After about 3.5 seconds of black or flat frames, the status line explains that an exclusive full-screen game cannot be captured (use borderless or windowed mode) or that the region should be chosen again.
- When the overlay covers the region, you are asked to move it.

References are stored only in the app's `character-references` folder, per repository, as reduced 24×24 pixel features. Full screenshots are never saved or uploaded. App updates keep this folder. After changing the resolution, HUD scale or the game's interface, choose the region and save references again.

## Why some bindings can't be clicked

Bindings that can't be sent show the reason and the original text. You can also hide them with "Hide bindings that cannot be sent".

| Reason | Example | What to do |
| --- | --- | --- |
| Mouse buttons | `VK_LBUTTON`, `VK_XBUTTON1` | Usually clicks or drags in a Mod's own menu that need the pointer on the game screen. Use the mouse directly. |
| Controller buttons | `XB_LEFT_THUMB`, `XB_DPAD_UP` | Keyboard simulation can't produce controller input. The same section usually has a keyboard binding, which the panel lists. |
| System combinations | `alt F4`, `WIN` key | Disabled to avoid closing the game or triggering system features. Change the key in the Mod's INI if you need it. |
| Unrecognised or contradictory | Typos, a key both required and excluded | Check the `key =` line in the Mod's INI. |

## Supported keys

- Parsed with 3DMigoto rules: the last key triggers and earlier keys must be held (for example `VK_RETURN VK_UP`); `no_` can exclude any key. Letters, digits, F1–F24, the numeric keypad, navigation keys, common punctuation keys and Ctrl/Alt/Shift combinations are supported.
- Reads enabled INI files and skips `DISABLED` files and folders. Read-only; Mod INI files are never changed.
- To change a Mod's key, click **Show INI file**, edit the `key =` line and press F10 in game. In copy mode, edit the deployed copy as well. Updating the Mod replaces the edit. State slots hold parameter values, so restoring one never changes keys, and the overlay hotkey (Ctrl + Alt + K) only shows and hides the overlay.
- Set in the **Sending** module: sends scan codes by default, with a virtual-key mode as an alternative. Tap duration is 200 ms by default and can be set from 100 to 2000 ms; hold-type bindings use a separate duration. In scan-code mode the keypad digits need Num Lock on; use Toggle Num Lock on the page.
- Before sending, the target process and window are checked, and the manager makes sure no other key is held. Keys pressed by the panel are released when it finishes, loses focus or closes. Keys are sent only when you click; character detection never triggers a shortcut by itself.
- One key may trigger several Mods; the panel can't work around key conflicts in the loader. INI conditions are shown for reference and are not assumed to hold in the game.

## Troubleshooting

- The game doesn't react: make sure the target is the game itself and sending is on; look for a permission notice; try both scan-code and virtual-key modes; try a 500 ms press.
- Each click writes a local diagnostic line to `WinUI3/diagnostics/shortcut-input.jsonl` (input mode, key, count accepted by Windows, foreground window, permission check). Nothing is uploaded. Windows accepting the input doesn't guarantee the game ran the Mod action.

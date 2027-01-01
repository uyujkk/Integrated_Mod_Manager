# Quick Start

> For 5.2 and later; pictures from 5.0.0. [中文](../zh-CN/快速上手.md) · [Full user guide](./User-Guide.md) · [Documentation index](../../README.md)

## Install and set up

1. Install the .NET 8 x64 runtime. Then run the installer `Integrated_Mod_Manager-Setup-vX.X.X.exe`, or fully extract the ZIP into a short, writable folder. Do not run it from inside the ZIP.
2. Run `IntegratedModManager.exe` and keep `WinUI3`, `LocalUpdateAgent.exe` and the other files beside it. On a first install it picks the language from Windows and asks which game you manage; **Set up later** skips the question.
3. Create or select a repository on the Dashboard: set **Mod Storage Folder** to the root of your two-level library and **Target Folder** to the Mods directory read by the game or XXMI.
4. Optional: turn on directory-link deployment and choose an external launcher; Endfield repositories can use the integrated launch.
5. Open the Repositories page. While the repository isn't set up, a **Get started** card lists the remaining steps.

After a first install, the dashboard has a **First steps** card at the top: set the paths, add a first Mod, turn a Mod on, find features with the search, and look at shortcuts and the overlay. Each one ticks itself off when you do it, and its button takes you to the place. **Hide** closes the card; bring it back from the search with **Show the first steps**. It never pops up or covers the page.

![The First steps card at the top of the dashboard: three tasks ticked off, the other two each with a button that takes you there](../../assets/screenshots/dashboard-v5.0.0.png)

Recommended structure: `Mod Storage\Character\Specific Mod\files…`. The first level is a character or category; the second level is the complete Mod folder that gets deployed.

## Features at a glance

- **Navigation and search:** `Ctrl+K` (or the search box in the title bar) opens the search. By default it is **Detailed**: before you type, it fills the window like the Windows 8 start screen, every feature a tile grouped by page and scrolling sideways (the mouse wheel too), the main ones as wide tiles that also say where they are (settings have no tiles; type to find them); pointing at a tile shows where it is. The first time you click one, it opens that page and outlines the place in the accent colour; after that a click uses the feature directly. It opens with an animation from the bottom-left corner, the page showing through blurred behind it, and Tab moves between the groups. Typing finds features, pages, and the current repository's characters and Mods; features are found by other words too (for example "rollback" or "d3dx_user"). Switch to **Brief** in Settings › Appearance and Language › Search style. The **?** button in the title bar opens the guide for the page on screen. After a first install, four pages show one tip each; it is gone once you click its ✕ or go to another page. The navigation starts folded to its icons, and download progress sits at its foot.
- **Repositories and character avatars:** one repository per game; characters show avatars you can replace or bind to a catalog character.
- **Deploying Mods:** Mod rows show a thumbnail, tags, the number of key bindings, size and deploy state, with deploy-state filters. Double-click a Mod or use the deployment button in Details; do it again to remove. With directory links, each character keeps one enabled Mod by default; allow several per character from the character menu.
- **Import:** ZIP, 7Z, RAR, TAR and more, with Import or drag-and-drop onto the Mod area.
- **Previews and information:** previews are detected or dragged in; the information table shows and edits the source link and tags, copies the location and shows the size.
- **State slots:** every Mod has a Default slot; save a Mod's values as named slots with an optional picture, write them as Mod defaults, import a variant file, or snapshot the whole `d3dx_user.ini`. [Details](./State-Slots.md)
- **Shortcuts and overlay:** click to send a Mod's keys; the overlay (Ctrl + Alt + K) switches Mods, chooses the target window, saves presets (sending F10 first) and hot-switches slots in game; it follows the app's theme, sizes itself to its content, and keeps compact view, click-through and opacity in its ⋯ menu. [Details](./Shortcut-Panel.md)
- **Combination presets:** save the enabled Mod set with its values; restore the set, then the values; export bundles. [Details](./Combination-Presets.md)
- **Sharing and batch actions:** share a preset as a small file without Mod files; **Batch** above the Mod list adds several Mods to a preset, copies or exports them as a bundle, or deletes them.
- **Other games:** Genshin Impact, Honkai: Star Rail and Zenless Zone Zero repositories start through XXMI with **Run Launcher**.
- **Endfield, EFMI and EFF:** an **Endfield · EFF** repository installs EFF and keeps its Mods apart from EFMI's. EFF works with Vulkan, so DLSS Frame Generation and other newer display technology can be used on a graphics card that supports it, usually without noticeable stutter. A plugin converts EFMI Mods to EFF, also right after a download from the Online page. **Using EFMI or EFF may get your account banned; try it with a spare account first.** [Details](./User-Guide.md#49-endfield-eff-repositories-and-mod-conversion)
- **Online browsing:** browse GameBanana by character, keep favorite characters and authors, download later or in batches, with large files in parts that go on where they ended and automatic install, and like a Mod on its GameBanana page inside the manager. [Details](./Browse-and-Download.md)
- **Mod updates and safety:** tracked online installs notify you of updates, and the Updates page filters and searches them; conflicts are checked and failures roll back.
- **App updates:** download, install and restart after confirmation, with rollback on failure.
- **Settings:** Chinese, English and Russian, starting as administrator, a theme that can follow Windows, high contrast, density and reduced motion; **Storage** shows backups and caches and cleans them up; export sanitized diagnostics.

## Common actions

| Action | How |
| --- | --- |
| Deploy or remove a Mod | Double-click it, or use the deployment button in Details |
| Change an avatar, rename, open the folder, allow several Mods | Select a character, then use the buttons beside the Mod card title (or right-click it) |
| Find where a feature is | `Ctrl+K`; the detailed search lists every feature and its place |
| Save a state slot | Select a Mod → State Slots tab |
| Save or restore a combination | Presets at the top of Repositories |
| Share a preset | Presets → Share preset / Import shared preset |
| Act on several Mods | **Batch** above the Mod list |
| Work in game | Press Ctrl + Alt + K for the overlay |
| Convert EFMI Mods to EFF | Install the plugin on **Plugins**, then tick Mods on **Convert** |
| Download an EFMI Mod and convert it | With the plugin installed, a Mod's details on **Online** → **Download and Convert to EFF** |
| Clean up older Mod versions, backups and caches | **Settings** → **Storage** |
| Import an archive | Select a character, then Import or drag onto the Mod area |
| Search features, pages, characters and Mods | `Ctrl+K` |
| Set a preview | Select a Mod and drag an image onto Preview |
| Refresh the page | `F5` |
| Switch sections | `Alt+1` – `Alt+5` |
| Focus search / open the Updates page | `Ctrl+F` / `Ctrl+U` |

## Important notes

- Endfield needs the manager to run as administrator for keys to reach the game; while elevated, drag-and-drop is blocked, so use the file picker.
- The app is not commercially code-signed, so SmartScreen may warn about an unknown publisher. Download only from the official GitHub Releases page.
- Online features never bypass logins, payments, subscriptions, permissions or author restrictions.
- Back up the app folder and the loader's active `d3dx_user.ini` before upgrading. Undoing a deployment does not undo parameters.
- **Third-party Mods and loaders, EFMI and EFF included, may lead to account penalties or bans.** Try them with a spare account first. Check configs, screenshots and diagnostics for personal paths or account details before sharing.

Project: <https://github.com/uyujkk/Integrated_Mod_Manager>

# Integrated Mod Manager User Guide

> For 5.2.1 on Windows 10/11 x64. Tool author: uyujkk.
>
> This is an unofficial fan-made tool. It is not affiliated with, authorized, endorsed, or sponsored by XXMI, any game publisher, or related developers.

[中文](../zh-CN/用户手册.md) · [Quick Start](./Quick-Start.md) · [Documentation index](../../README.md) · [Changelog](../../releases/CHANGELOG.md) · [Latest release](https://github.com/uyujkk/Integrated_Mod_Manager/releases/latest)

**Topic guides:** [Shortcut panel and overlay](./Shortcut-Panel.md) · [State slots](./State-Slots.md) · [Combination presets](./Combination-Presets.md) · [Browse and download](./Browse-and-Download.md) · [Endfield launch](./Endfield-Launch.md)

## 1. What the app does

Integrated Mod Manager organizes locally stored Mods into independent repositories and copies or links a selected complete Mod folder into the directory read by a game or Mod loader. It also provides character avatars, archive import, previews and source links, a shortcut panel and always-on-top overlay, single-Mod state slots, combination presets, online browsing and downloading, update tracking, conflict checks, transactional rollback, an integrated Endfield launch, app updates, and diagnostics.

The left navigation contains, from top to bottom:

| Entry | Purpose |
| --- | --- |
| Search | Opens the search (`Ctrl+K`): in the detailed style it lists every feature and where it is, and takes you there; it also searches the pages and the current repository's characters and Mods, or runs Import Mod and Refresh repository. Core and common features carry a label, and **Close** beside the search box closes it without `Esc` |
| Dashboard | The current repository's status and counts, paths, a character overview, repository cards and quick actions; create or switch repositories; Endfield launch method |
| Repositories | Characters, the Mod list and details; Files, Covers and combination presets; deployment, previews, shortcut notes and state slots |
| Convert | Turns EFMI Mods into EFF ones; shown while an Endfield repository is chosen and the converter plugin is installed |
| Online | Browse GameBanana by character; a details drawer shows images, requirements and installed status, then download |
| Updates | Tracked Mods, download history, install safety and install backups; the entry shows how many updates there are |
| Shortcuts | Click to send a Mod's keys, open the always-on-top overlay, follow the active character |
| Downloads | At the foot of the navigation: the running count and progress, conversions included; click to open the task list |
| Plugins | Optional extras to install, update and remove; the app works the same without them |
| Settings | Language, theme, density, motion, repository online categories, app updates and diagnostics |

![Dashboard with the navigation opened: the First steps card at the top (three of five done), the active repository and quick actions](../../assets/screenshots/dashboard-v5.2.0.png)

The navigation starts folded to its icons. On wide windows the button at its top opens and folds it, and the choice is saved; narrow windows always use the icons.

After a first install, Repositories, Online, Updates and Shortcuts each show one tip at the top, saying where the page's buttons are. It is gone for good once you click its ✕ or go to another page. The **?** button beside the search box in the title bar opens the guide for the page on screen.

## 2. Installation, startup and upgrades

### 2.1 Requirements

- Windows 10 version 1809 or later (Windows 11 recommended), 64-bit (x64).
- The .NET 8 x64 runtime. The Windows App SDK is bundled; regular users do not need Visual Studio or the .NET SDK.
- Network access for online Mods, translation, update checks and GitHub reports.

### 2.2 Install and run

[GitHub Releases](https://github.com/uyujkk/Integrated_Mod_Manager/releases/latest) has two downloads of the same program; `SHA256SUMS.txt` lists the SHA-256 of each (before 4.8.9 each download had its own `.sha256`):

- **Installer** `Integrated_Mod_Manager-Setup-vX.X.X.exe`: run it and follow the steps. It installs for your Windows account only, without administrator rights, by default into `%LOCALAPPDATA%\Programs\Integrated Mod Manager`, and adds a Start menu entry (and, if you tick it, a desktop shortcut). Folders under Program Files or Windows are refused, because the app writes its settings, caches and backups into its own folder. If the .NET 8 runtime is missing, it offers to open the download page. Uninstall it from Windows Settings > Apps: the program files go, including ones added by in-app updates, and your settings, repositories, caches and backups stay in the folder.
- **Portable ZIP** `Integrated_Mod_Manager-vX.X.X.zip`:
  1. Fully extract it to a short, writable folder. Do not run it from inside the archive.
  2. Keep `IntegratedModManager.exe`, `LocalUpdateAgent.exe`, the compatibility entry `ModFolderCopier.exe` and the `WinUI3` folder together.
  3. Run `IntegratedModManager.exe`.

Both update in the app the same way. Neither carries the manuals: the start guide in the package links to them on GitHub, and the app opens them from **Help**.

On a first install the app picks Chinese or English from the Windows display language and asks which game's Mods you will manage; the choice fills in the default repository's online category and wiki. **Set up later** leaves the repository without a game, and you can choose one on the Dashboard at any time. Upgrades keep your language and repositories and don't ask.

The executables and the installer are not commercially code-signed, so SmartScreen may report an unknown publisher. Download only from this project's Releases page and do not disable Microsoft Defender to run it.

### 2.3 Upgrading

- 4.x and 5.x stable releases can update in the app (section 10), or you can extract the new release to a new folder. To migrate by hand, close both versions, then copy `WinUI3/config.ini` and `WinUI3/beta-shell.json`.
- Back up the app folder, the target Mods folder and the loader's active `d3dx_user.ini` first.
- Do not let two managers write to the same target folder.
- Upgrade notes for 4.0, 4.1 and 4.1.1 are kept in the [archive](../archive/).

## 3. Repositories and folder model

Each repository stores its own name, Mod storage folder, target folder, optional launcher, online source and category IDs, Wiki address and notes. Use separate repositories for different games, loaders or test setups.

```text
Mod Storage Folder
├─ Character or category A       <- first level
│  ├─ Mod A1                     <- second level, the deployment unit
│  └─ Mod A2
└─ Character or category B
   └─ Mod B1
```

- The first level is a category, usually a character; the second level is a complete Mod folder.
- The target folder is usually the `Mods` directory read by XXMI or the game.
- On a dashboard repository card, click **Switch to this repository**, or **Manage** to open its Mods; the card's **More actions** edit the repository, open the game Wiki or delete it (the last repository can't be deleted). The current-repository strip at the top also switches, edits and opens folders.
- The **New repository** menu offers game presets (Endfield, Zenless Zone Zero, Genshin Impact, Honkai: Star Rail) or a blank repository.
- The repository editor's **XXMI importer** decides how **Run Launcher** starts the game through XXMI: **Automatic (by game)** uses GIMI, SRMI or ZZMI for Genshin Impact, Honkai: Star Rail and Zenless Zone Zero; you can also pick GIMI, SRMI, ZZMI, WWMI or HIMI yourself (see 4.8).

## 4. Local Mod management

### 4.1 First setup

1. Create a repository on the Dashboard, or edit the default one.
2. Set **Mod Storage Folder** to the root of the two-level library and **Target Folder** to the directory read by the game or loader. The Dashboard path boxes show whether each path exists.
3. Optionally turn on directory-link deployment (4.4) and choose an external launcher.
4. Open the Repositories page and select a character and a Mod.

After a first install the Dashboard also has a **First steps** card: set the game and the paths, add a first Mod, turn a Mod on, find features with the search, and look at shortcuts and the overlay. Each task ticks itself off when you do it anywhere, and its button takes you to the place. **Hide** closes it; search for **Show the first steps** to bring it back. Upgrades do not get it.

While a repository isn't set up, the Repositories page shows a **Get started** card with three steps: choose the game, set the Mod repository folder, set the deploy target. Each step has its own button; the card disappears once all are done.

### 4.2 Character list and avatars

- Search characters by name; each item shows its Mod count. **New** above the list creates a character folder.
- Select a character and the Mod card heading has its avatar, rename (pencil) and open-folder buttons and a **Several at once** toggle. **More** above the list and the right-click menu of a character offer the same.
- Each character shows an avatar, taken from, in order:
  1. an `.imm_avatar.*` or `avatar.*` image in the character folder;
  2. a character you bound the folder to;
  3. the catalog character whose Chinese name, English name or alias equals the folder name (case, width and spaces are ignored).
- The catalog is shared with the Online page: the official operator list for Endfield (the built-in list fills gaps), the wiki plus GameBanana character categories for other games. A catalog older than a day refreshes in the background, so new characters appear within a day.
- Select a character and click the avatar beside the Mod card title (or **Avatar** in the More or right-click menu) to choose an image (copied into the folder; the old one is kept as `.imm_avatar.previous.*`), bind the folder to a character, restore the previous avatar, or remove the custom one.
- Clicking a character in the Dashboard's character overview opens its Mods on the Repositories page.

### 4.3 Deploying and removing

![Repositories page: the character list with All characters on top; the selected character's Mod card with rename, open folder, delete and Several at once in its heading; the selected Mod's details and deploy button on the right; the EFMI menu in the bar above](../../assets/screenshots/repository-v5.2.0.png)

- Switch between Files, Covers and Presets at the top; switching views never deploys Mods. In Covers, the button right of the search box chooses small, medium or large pictures.
- **All characters**, at the top of the character column, lists the Mods of every character together, each with its character's name. "1/3" after a character means that one of three Mods is enabled.
- Endfield repositories have an **EFF** or **EFMI** menu at the top: install and update EFF, check the Mods, open the game's Mod folder, choose copies or links, convert, and go to the repository of the other loader.
- Each Mod row shows a thumbnail, the name, tags, the number of key bindings, size and deploy state. **All Mods / Deployed only / Not deployed** above the list filter by deploy state; the search box filters by name.

![Covers with All characters chosen: small pictures of all sample Mods, each with its character's name, size and deploy state](../../assets/screenshots/repository-covers-v5.2.0.png)
- Single-click only selects a Mod and refreshes its preview, information, shortcuts and deployment state. Wide windows show details inline; narrow windows use Details. When a search or filter hides the selected Mod, the first visible Mod is selected instead.
- Double-click a Mod or use the deployment button at the bottom of Details to toggle it: a missing target folder is deployed, an existing same-named folder is removed. When deploying replaces another Mod of the same character, the hint at the bottom of Details names it.
- Right-click a Mod to deploy or remove it, open its folder, edit tags or delete it. Deleting removes the source Mod from the library after a confirmation, together with its links in the loader folder; when those links can't be checked, the Mod is not deleted and the dialog says why.
- **Batch** above the Mod list acts on several Mods at once: add them to a combination preset, copy them to a folder, export them as a combination bundle (Mod files only, no values) or delete them. Batch delete is permanent too, and keeps any Mod whose links can't be checked.
- When the character has no Mods yet, the list says why and offers Import, **Find online** and **Adopt an existing Mod folder**.
- Deploy, remove and profile changes create transactional backups and roll back on failure. The status bar shows whether the deploy target is connected.

### 4.4 Directory links and several Mods per character

- With **Deploy Mods with directory junctions** on, the loader and library share one copy of each Mod.
- By default each character keeps one enabled Mod: enabling another replaces the links of its other Mods.
- Turning a linked Mod off (double-click or **Remove from target**) removes only its junction; the Mod in the repository is not touched. A same-named link that points somewhere else shows where it points and asks first.
- Select a character and turn on **Several at once** beside the Mod card title (or check **Allow several enabled Mods** in the More or right-click menu) to keep several enabled for it.
- The repository editor can make several Mods the default, with individual characters turned back to one.
- In copy mode, .ini files you changed in the game's copy are kept when the Mod is disabled and put back when it is enabled again. When the Mod was updated in between, they are not put back, and the app says where your files are.
- Copy mode never removes sibling copies automatically (an EFF repository does, see 4.9). Restoring a combination preset asks first when it enables several Mods of a single-selection character.

### 4.5 Archive import

Supported: `.zip .zipx .7z .rar .cab .tar .tar.gz .tar.bz2 .tar.xz .tar.zst .gz .tgz .bz2 .xz .zst`. Select a character and use **Import**, or **Import Mod** in the `Ctrl+K` command palette, or drag an archive onto the Mod area (when running as administrator Windows blocks drag-and-drop; use the file picker).

- ZIP uses the built-in extractor; 7Z, RAR, ZIPX and CAB prefer bundled or installed 7-Zip; TAR formats use Windows `tar.exe`.
- Without 7-Zip, an installed Bandizip console tool `bz.exe` can be used (looked up in the app's `Tools` folder, the app folder, registered installations, standard folders and `PATH`). Windows `tar.exe` first checks every entry for unsafe paths, links and special files and stops if the check fails or is unsupported; RAR5 also gets a header check that rejects redirections, multi-volume archives, encrypted headers and self-extracting archives. A failed 7-Zip extraction is never retried with Bandizip.
- Each `tar.exe` or `bz.exe` call is limited to 10 minutes.
- Encrypted, damaged or incomplete multi-volume archives may fail.

### 4.6 Previews and Mod information

The app looks for `preview.*`, `cover.*`, `thumbnail.*` and `image.*`, then the first image in the Mod folder (PNG, JPG, BMP, GIF, WebP). The **Preview** tab in Details shows it at 16:9; drag an image onto the preview area to set it. Previews are kept when a Mod is updated.

From 4.9.0:

- Textures, normal maps, light maps and icons that a Mod's INI files refer to are never taken for previews.
- A Mod with several previews shows arrows and "file name · N / M" in the preview area. Browsing does not change the cover; when the picture shown is not the cover, **Set as cover** in the corner saves it, and the choice follows a renamed character.
- A Mod installed from the Online page without its own preview gets up to 8 of the GameBanana screenshots. A local Mod without a preview but with a known GameBanana source shows **Fetch preview from GameBanana**; nothing is fetched in bulk when a repository opens. When only some screenshots arrive, the button no longer shows; delete the `preview*` pictures in the Mod folder and fetch again to get the rest.
- Saved or imported previews never overwrite an existing file or a texture an INI file refers to; they use a name such as `preview-2` instead.

The information table below the preview shows:

- **Source:** the source link, opened in the default browser; the pencil button edits it.
- **Location:** the Mod's path inside the repository, with a copy button.
- **Tags:** local tags, with an edit button; see [Browse and download](./Browse-and-Download.md#local-tags-and-filters).
- **Size:** the Mod folder's size and file count.

### 4.7 Shortcut notes

- The Shortcuts tab in Details reads `[Key…]` sections from the Mod's INI files and formats action descriptions in the app language; you can edit the list without a row limit. Automatic scanning keeps up to 512 bindings.
- These are notes. To send keys by clicking, use the Shortcuts page on the left; see [Shortcut panel and overlay](./Shortcut-Panel.md).

### 4.8 External launcher

Choose a launcher executable and use **Run Launcher**; its folder is used as the working directory, which suits XXMI Launcher and similar tools. Endfield repositories can use the integrated launch instead; see [Endfield launch](./Endfield-Launch.md).

**Other games through XXMI.** When the launcher is `XXMI Launcher.exe` and the repository has an XXMI importer (automatic for Genshin Impact, Honkai: Star Rail and Zenless Zone Zero, or chosen in the repository editor), **Run Launcher** asks XXMI to start the game with that importer, without showing XXMI's own window. The manager first reads XXMI's configuration: if the importer isn't enabled or has no game folder it says so and stops, and if XXMI is already running it asks you to exit XXMI first. A configuration it can't read is left for XXMI to report.

### 4.9 Endfield EFF repositories and Mod conversion

> [!WARNING]
> **Your account may be banned.** EFMI and EFF both make the game load third-party files, and EFF's author warns of bans too. Nothing in this app, no check and no successful start makes them safe. Try them with a spare account first, and do not use them with an account you cannot afford to lose.

EFF and EFMI use different Mod formats. Keep your EFMI repository and choose **Endfield · EFF** when creating a new repository. Confirm the game folder containing `Endfield.exe` and choose a separate Mod library. If you need EFF, close the game and select **Install and start**. Native EFF Mods work without the conversion plugin.

**Why EFF: Vulkan.** EFF works when the game runs with Vulkan, so newer display technology such as DLSS Frame Generation can be used. It needs a graphics card that supports it (an RTX 40 or newer for DLSS Frame Generation); on such a card the game usually runs without noticeable stutter. The first start is slower while shaders are compiled. EFMI works only with DX11, which has no DLSS Frame Generation. If Vulkan crashes or stutters on your card, start with DX11: EFF works there too.

**Starting the game.** EFF loads with the game, so XXMI is not needed. Use the integrated launch and choose Vulkan or DX11 there, or name the official launcher in the repository; see [Endfield launch](./Endfield-Launch.md#vulkan-or-dx11).

**One loader at a time.** By default, enabling a Mod of one loader first disables the enabled Mods of the other, after asking. They are remembered, and **Switch back** restores them. To use both, turn on **Updates › Install and recovery › Allow EFF and EFMI at the same time**, start the game with DX11, and do not enable Mods of both for one character.

**Copies or links.** EFF Mods are copied into the game's `plugin\mods` by default, and enabling one replaces the character's other one unless the character may have several. With links (chosen on the Dashboard or in the **EFF** menu) EFF reads the files in your library: this saves space and switches faster, and what you set in the game is saved in the library. Links need EFF 2.0.41 or later, a disk of this PC and one `mod.ini` in the Mod's top folder.

**Checking Mods.** **Check EFF Mods** in the **EFF** menu finds EFMI Mods, older formats, missing dependencies and Mods EFF left out. The full check downloads the EFF author's tools once, after asking.

<img src="../../assets/screenshots/loader-menu-v5.2.0.png" width="640" alt="The EFF menu of an Endfield EFF repository: the installed version and that Mods are copied, set up EFF, check EFF Mods, open the game's Mod folder, choose copies or links, convert, and go to the EFMI repository">

To convert older EFMI Mods, follow these steps.

1. Install **EFMI Mods to EFF** on the **Plugins** page. The side bar then shows **Convert** while an Endfield repository is chosen.
2. The EFMI Mods of all characters are listed on the left. Tick the ones you want and press **Convert the … selected**. You can also right-click a Mod on **Repositories** and select **Convert to EFF**, or choose it under **Batch**. The first conversion asks before downloading Endfield Studio and its tools. Allow about 330 MB for the download, or 100 MB when Blender 5.2 is installed already, and 2 to 3 GB on disk.
3. The right side shows which Mod is being converted, the step, the time spent and a running log. It goes on when you leave the page, and **Downloads** at the bottom left shows it too. IMM converts one Mod at a time and continues if a Mod fails. You can cancel a job, stop the queue or retry a failure. Closing IMM ends the queue. Select the Mods again after restarting.
4. Check the results under the same character in the EFF repository. IMM keeps the originals and leaves new Mods disabled. Check any missing switches or parts before using the result. A batch skips existing folders with the same name, even with one box checked. To convert one again, use the right-click action, which asks whether to replace it or to save another copy.
5. A folder that holds several separate Mods gives one result for each, named "folder - Mod". Mods put together from modules are not supported yet. An add-on without its main part cannot be converted either; the message names what is missing.

![Convert page: the EFMI Mods of all sample characters with check boxes, one being converted and two waiting; on the right its step, time and log with Stop and Stop all, and the options below](../../assets/screenshots/convert-v5.2.0.png)

**Renewing converted Mods**: after an update of the plugin, Mods that an earlier version converted are marked *Can be renewed*. Choose **Can be renewed** in the filter of the Convert page, select all and press **Convert again and replace** to bring them new features and fixes at once. The current options are used. The new one keeps the folder, the names, keys and defaults of the switches, the values saved in the game and the previews; switches that could not be kept are named. The earlier one is backed up first. A Mod that is enabled as a copy is copied again, and an enabled Mod is replaced only once the game is closed. For the Mods under *Not converted yet* and *All*, the option **Mods that were converted before** says whether to skip, to replace or to save another copy. A Mod of the same name from elsewhere is never replaced.

**Download and convert**: once the plugin is installed, the details of an EFMI Mod on the Online page have **Download and Convert to EFF**, as do its right-click menu and the **Select File** window. The Mod is downloaded into the EFMI repository and then converted into the EFF one. A file that is in the EFMI repository already is converted without another download. For a batch, tick **Convert to EFF after the download**. In the EFF repository (since 5.2.1) the download button of an EFMI Mod does both by itself, without a second button, and so do **Select File** and a batch; a Mod for EFF is downloaded as always.

**Converting while the game runs**: compressing textures is heavy work, and the game has stopped responding while its own graphics card did it. So **Compress textures on integrated graphics or CPU** under *Advanced settings* is on by default: it uses the integrated graphics, or the CPU where there is none, and leaves the graphics card alone, so Mods can be converted while the game runs. With the option off, or with an older plugin that does not have it, a conversion waits and starts by itself once the game is closed. One that is running when the game starts stops, and begins again after the game.

![Convert page with the Can be renewed filter: a Mod an earlier plugin converted; on the right Advanced settings with Compress textures on integrated graphics or CPU turned on and Physics not available, the AI assistant, and what the conversion uses with versions](../../assets/screenshots/convert-renew-v5.2.0.png)

**Physics** is shown in grey under *Advanced settings* and cannot be chosen for now. A Mod with physics can make the game stop responding; this has been reported to the author of EFF ([EFF #40](https://github.com/ssice-a/EFF/issues/40)).

**Clashing keys**: some EFMI Mods are switched in a menu of their own. After a conversion each switch has a key, such as Ctrl+Shift+1 or Alt+5. In the open world most of these are the game's shortcuts too, so pressing them also dodges or uses a skill. Click the switch on the overlay with Alt held, which sends none of these keys; to use the keyboard, open a menu or the character page first.

**Options**: *Highlights* and *Fade when switching* count for every later conversion, also from the right-click menu and in a batch. Use the *Options for problems* only when a conversion failed or a Mod looks wrong. When the error of a failed conversion points at an option, the page offers a button that changes it and tries again.

**AI assistant**: off by default. Turn it on, press **Copy the connection settings**, and paste them into an AI program on this computer that supports MCP. The AI can read conversion errors, try again with other options, and change the names, keys and defaults of a converted Mod's switches. You confirm conversions and changes in a dialog. One approval covers up to three attempts for that Mod. The settings are backed up before a change and can be restored. The manager opens no network port, but the AI you connect sees Mod names, logs and switch settings, and a cloud AI uploads them. Without MCP, **Copy the diagnosis** gives you the error to paste into any AI.

**The overlay's Performance page** is there while an EFF repository is chosen. From EFF's log, every 30 seconds, it shows the average FPS, the frame times and the time EFF itself takes. Export a report on the performance page of EFF's panel to see video memory, memory and what each Mod takes as well. For live figures use EFF's own small monitor window, which the overlay keeps clear of when it opens.

**What the conversion uses** names the version of the plugin and of each tool. Newer ones can be fetched there; otherwise the tools update themselves with the next conversion.

Removing the plugin from **Plugins** removes its downloaded tools and keeps converted Mods in the repository.

## 5. Single-Mod state slots

Select a Mod and open the **State Slots** tab to save the Mod's current `global persist` values as named slots, several per Mod. You can also write a slot as the Mod's defaults, import a variant file, snapshot the whole `d3dx_user.ini`, and hot-apply while the game runs. See [State slots](./State-Slots.md).

<img src="../../assets/screenshots/state-slots-v5.2.0.png" width="300" alt="State Slots tab: the loader parameter file, the selected Everyday slot with its update and rename buttons, its two saved values, Save Slot, Delete Slot and Restore Loader State">

The two buttons beside the slot list update the selected slot with the current values and rename it. Every Mod gets a **Default** slot with its original defaults; restoring it reads what the Mod declares now, so it follows Mod updates. When you save a slot, the Mod menu's open state, page and position are left out by default, and the main window lists them so you can keep any. A selected slot can have a picture (captured from the game, an image file, or cleared) that shows in the overlay and in restore dialogs.

## 6. Shortcut page and overlay

The Shortcuts page lists a Mod's INI key bindings and sends them to the game window with a click. The always-on-top overlay (Ctrl + Alt + K) works over the game: switch enabled Mods, choose the target window and turn sending on, save a combination or single-Mod preset (F10 is sent first), hot-switch state slots, and follow the active character. Since 4.8.2 it has its own title bar with a status dot, follows the app's theme, sizes itself to its content and remembers its size and place on each display. Endfield needs the manager to run as administrator. See [Shortcut panel and overlay](./Shortcut-Panel.md).

In the overlay's **⋯** menu, **Compact** keeps only the Mod, slots and keys, and **Click through** leaves it visible but ignores the mouse until you press the show/hide hotkey; **Clear**, **Balanced** and **Minimal** set its looks in one click, and **Automatic contrast** switches between dark and light text over bright or dark scenes. It can take a picture when saving a preset, frame a character as a slot's picture, and switch slots by picture. The Shortcuts page also sets the loader's auto-save interval.

## 7. Combination presets and bundles

Open **Presets** at the top of Repositories to save the enabled Mod set, optionally with `d3dx_user.ini` values; restoring brings back the set first, then the values. Bundles export a preset with its Mod files for installation in another repository. See [Combination presets](./Combination-Presets.md).

**Share preset** writes a small file with only the Mods a preset uses and their values, without Mod files; **Import shared preset** shows how many of those Mods this repository has and imports the ones it has. Presets can have a picture too.

## 8. Online browsing and downloads

The Online page browses GameBanana by character, with favorite characters and authors, download-later lists, batch downloads, search and sorting, a details drawer and a full-size gallery. The drawer's heart button opens the Mod's GameBanana page inside the manager, where you can sign in to like it (4.8.2); Settings → **Clear GameBanana sign-in** removes that sign-in. Downloads are extracted and installed automatically and their source is recorded; the download history is on the Updates page, and running tasks also open from **Downloads** at the foot of the navigation. See [Browse and download](./Browse-and-Download.md).

Every card has three buttons on the right: **Save for later** (a clock), open page and download; the bottom of the details drawer has **Save for later** too. Under the author in the details, **Save author** and **All works by …**.

![Online page: category tabs and subcategory chips, browsing by character, the toolbar, cards marked EFF or EFMI, and the open details drawer (Save author under the author; download, Download and Convert to EFF and Save for later at the bottom)](../../assets/screenshots/online-details-v5.2.0.png)

The app never bypasses logins, captchas, payments, subscriptions, permission checks or author restrictions; requirement hints are best-effort and the author's page is authoritative.

## 9. Updates page: Mod updates, safety and tasks

The top of the Updates page shows the check status of the tracked Mods and **Check Now**; below it are three views: **Mod updates**, **Download history** and **Install and recovery**. The view you pick is remembered. Lists only build the rows on screen, so they stay smooth with many entries.

![The Mod updates view after a check: status filters, three sample tracked Mods, one of them with an update and Download and replace, open-folder, open-page and More buttons on each row, and the check interval below](../../assets/screenshots/updates-v5.2.0.png)

### 9.1 Tracked Mod updates

Online installs record the remote ID, source link, preview and update time. Check manually or every day, three days or week (**Check interval** is below the list). From 4.9.0 up to 25 Mods are checked in one request; when GameBanana limits the requests, the Mods left out are checked next time.

- Each row shows a thumbnail, the title, the recorded and latest dates, and a status: update available, check failed, not checked or up to date. Updates come first.
- **All / Updates / Check failed / Up to date** above the list filter by status and show counts; the search box filters by name.
- Each row has its actions on the right: open the local folder, **Download and replace** when there is an update (the old files are backed up first), open page, and More (for example delete the tracking record). Deleting a tracking record never deletes local files.

### 9.2 Conflict detection

Before installing or applying a profile, target paths and INI conflicts are checked. Review conflicts so different Mods don't overwrite the same files or keys. Broken directory links are detected and can be cleaned up.

### 9.3 Backups and rollback

The **Install and recovery** view has the **Detect conflicts before install** switch, **Undo Last Mod Change**, a way into the combination presets, and **Install Backups**.

![The Install and recovery view: Detect conflicts before install, Allow EFF and EFMI at the same time, Undo Last Mod Change, the way into combination presets, and Install Backups](../../assets/screenshots/updates-recovery-v5.2.0.png)

- Deploy, remove and profile changes create transactional backups and roll back on failure; the latest change can be undone by hand.
- The backup list shows time, affected Mods and size, with a Restore action. Set a 0.5–100 GB cap in the **Install Backups** card on the Updates page; older backups are pruned beyond it.
- When a Mod is updated or converted again, its earlier version is kept in `.imm-mod-update-backups` beside the repository. The same cap applies to these separately: beyond it the oldest go first, except those of the last 7 days.
- To clean up by hand, see *Storage* in [11.2 Local data](#112-local-data).
- Parameter writes keep their own backups (`d3dx_user.ini.imm-persist-*.bak`, `.imm-snapshot-*.bak`) beside the parameter file. Undoing a deployment does not undo parameters.

### 9.4 Download history and tasks

**Download history** rows show an outcome icon, the title and the last status, with **All / Completed / Failed / Canceled** filters; every row has **Open Folder**, and **Clear Finished** clears the list. Running tasks appear under **Downloads** at the foot of the navigation, where you can cancel them; failed ones can be retried, see [Browse and download](./Browse-and-Download.md#download-task-center). An empty history has a button that takes you to the Online page.

![The Download history view: completed conversions and downloads, a failed and a canceled sample, each with Open Folder](../../assets/screenshots/updates-downloads-v5.2.0.png)

## 10. App updates

- In Settings → **Project Links and App Version**, turn on **Check for app updates at startup**, pick an **App update interval**, or click **Check App Updates**. A new release always asks first; nothing is installed silently.
- After confirmation the app downloads the Release ZIP, shows progress, verifies it, and the separate updater replaces the files and restarts. Repositories, paths, UI settings, Mod notes, presets, slots and SQLite data are kept.
- Old files are backed up, and a failed start rolls back. The updater supports paths longer than 260 characters.
- You can also place a correctly named newer ZIP in the app folder and restart; the app detects it and asks.
- To check a download by hand, compare `Get-FileHash <file>` with its line in `SHA256SUMS.txt` (before 4.8.9: the `.sha256` with the exact file name). The in-app update finds the ZIP's line itself.
- From 4.8.3, releases also have a Developer Tools ZIP. The app's updater downloads only the app's own ZIP and never installs or updates the Developer Tools; download them again after an upgrade if you use them (see 11.3).
- Local preview builds don't check for or install app updates. To move from a preview back to a stable build, quit the manager, extract the stable ZIP over its folder (configuration, repositories and backups are kept), then check the update settings above. Previews before 4.6.0 saved both settings as off, so turn them on once; from 4.6.0 on, previews leave them unchanged.

## 11. Settings, data and privacy

### 11.1 Interface and accessibility

On wide windows Settings shows two columns. **Appearance and Language** has the language (Chinese / English / Russian), theme (Follow system / Light / Dark), density (comfortable / compact), reduced motion, minimize to tray and **Start as administrator**. The last one is needed to send keys to games that run as administrator, such as Endfield: Windows asks at every start, and while elevated files cannot be dropped on the window. High contrast, Tab navigation, screen-reader names and display scaling are supported as well. Restoring a maximized window shrinks it to 80% of the work area, centered. Opening or closing a card keeps every group in its column. The feedback cards list the QQ group and the Discord server; What's New and the release notes in Settings also have **Join the Discord server**.

**Network** chooses how the Online page, app updates and character lists reach the internet: **Use the system proxy** (the default: the proxy set in Windows), **Use this proxy** with an address such as `http://127.0.0.1:8080` or `socks5://127.0.0.1:1080` (a user name and password are not supported; until an address is saved, the system proxy is used), or **No proxy**. A change applies to the next request, and the GameBanana page uses it the next time it opens. **Test connection** tries GitHub, GameBanana and the official Endfield site with the current setting and shows how long each took or why it failed.

### 11.2 Local data

Most data is under `WinUI3`:

| File or folder | Contents |
| --- | --- |
| `config.ini` | Theme, language, shortcut notes, Mod links and online install sources |
| `beta-shell.json` | Repositories, current page, online categories, update options, `ConfigurationProfiles` presets and `ModPersistentSlots` state slots |
| SQLite database (`cache/app-index.db`) | Online pages, characters, details, metrics, favorites, versions and file index |
| `cache/online-images` | Re-creatable online image cache |
| `cache/plugins`, `cache/eff` | Installed plugins; EFF's package and checking tools, which can be downloaded again |
| `snapshots/user-ini` | Whole `d3dx_user.ini` snapshots |
| `snapshots/preset-previews` | Pictures of state slots and combination presets; they stay on this PC and are not added to diagnostic reports |
| `backups` | Configuration, install transaction, app update and Endfield launch backups; settings you changed in copies (`copied-settings`) and EFF's backups (`eff-install`, `eff-settings`, `eff-state`, `eff-tuning`) |
| `diagnostics` | Local diagnostics such as the shortcut send log |

What the conversion plugin downloads (2 to 3 GB) is not under `WinUI3`: it is in `IMM-Plugins` at the root of the app's drive, or in `%LOCALAPPDATA%\IMM` when the app is on the system drive. Removing the plugin removes it. In an EFF repository a Mod's values are in the `state.ini` of its folder.

**Storage** in the settings shows a coloured bar with the share of each of these and lists their sizes below it, where they can be cleaned up one by one. Point at a part of the bar for its name, size and share.

![Storage in the settings: the coloured bar and below it older versions of Mods, install backups, app update backups, the online cache and conversion data, each with its size and Clean up](../../assets/screenshots/settings-storage-v5.2.0.png)

| Item | Automatically | By hand |
| --- | --- | --- |
| Older versions of Mods | Beyond the backup cap the oldest go, except those of the last 7 days | All are deleted and cannot be restored |
| Install backups | Beyond the backup cap the oldest go | The last one stays, so that it can be undone |
| App update backups | The last 3 are kept | All are deleted |
| Online cache | Beyond 250 MB the pictures not used for longest go | All of it is deleted and downloaded again when needed |
| Conversion data | Character data goes above 5 GB | Character data is deleted, the converter stays |

What belongs to an update or a conversion in progress cannot be cleaned up. Backups of the configuration and of EFF's state are small, keep only the latest few and are not listed.

Configuration writes are atomic with rotated backups; a damaged main configuration is recovered from the latest valid backup when possible. The loader's `d3dx_user.ini` may be outside the app folder; select the active file and back it up separately.

### 11.3 Diagnostic report

**Export Diagnostic Report** in Settings → **Diagnostics and Issue Report** collects the app version, a system summary, error logs and a sanitized configuration summary, excluding private paths and credentials. The GitHub option opens a pre-filled issue; nothing is submitted automatically, so review it first. The same card lists the feedback QQ group 1041384622, with a button to copy the number: report problems and share tips there, and Arknights and Arknights: Endfield players are welcome for everyday game chat and joining offline events such as Ambience Synesthesia. The card also has a button that opens the [Discord server](https://discord.gg/G9nszEQgrV).

**Developer Tools** in the same group opens the Developer Tools (a separate download with every release from 4.8.3), or the release page when they are not installed (the command palette, Ctrl+K, has Open Developer Tools too). Extract `Integrated_Mod_Manager_Developer_Tools-vX.Y.Z.zip` into the app's folder; it creates a `DeveloperTools` folder beside `IntegratedModManager.exe`. The tools look at the app's data without changing it: copy records, state slots and broken links, the logs, cache sizes (online caches and the GameBanana sign-in can be cleared after a confirmation, only while the app is closed), a Mod's key bindings, translations, and a sanitized diagnostic report with counts of the 4.5+ data. See the [Developer Tools README](../../../tools/DeveloperTools/README.md).

## 12. Keyboard

<img src="../../assets/screenshots/feature-search-results-v5.2.0.png" width="620" alt="Searching for slot: features grouped by page, each saying where it is">

| Key | Action |
| --- | --- |
| `Ctrl+K` | Open the search; arrow keys choose, `Enter` opens or takes you to a feature, `Esc` closes |
| `Alt+1` – `Alt+5` | Dashboard, Repositories, Online, Updates, Settings |
| `Ctrl+F` | Focus search (online search on the Online page, character search elsewhere) |
| `Ctrl+U` | Open the Updates page |
| `F5` | Refresh the current page (reload the online list, or refresh the repository) |
| `Ctrl + Alt + K` | Show or hide the overlay (can be changed or disabled) |
| `Enter` | Run the selected item's main action |
| `Esc` | Close the online details drawer, the image viewer or the command palette |
| `Left` / `Right` | Change image in the full-size viewer |

**Finding features:** the search has two styles, set in Settings › Appearance and Language › Search style. **Detailed** (the default) opens like the Windows 8 start screen: it fills the window with a tile for every feature (the main ones wide, with their place on them; settings have no tiles and are found by typing), grouped by page and scrolling sideways; pointing at a tile or moving to it with the arrow keys shows where it is underneath, and typing turns it into search results; **Brief** lists pages and commands, and shows matching features as you type. Picking a feature opens its page, unfolds the group it is in and outlines it in the accent colour for a few seconds, with the keyboard focus on it; a feature that needs a selected character or Mod first says where it is at the bottom of the window. Only the first pick shows the place; after that, picking a feature uses it directly: it presses the button, opens the group or the list, or switches the view. Features that change data or flip a switch (turning a Mod on, deleting, saving a slot, restoring, undoing and the like) only get the keyboard focus, so you press them yourself. On the tiles, Tab moves to the next group and Shift+Tab to the previous one. The **?** button in the title bar opens the guide for the page on screen.

![The detailed search style: a start screen of tiles grouped by page; wide tiles say where they are](../../assets/screenshots/feature-search-v5.2.0.png)

## 13. Troubleshooting

- **Online data is empty or fails to load:** check the category ID and that GameBanana is reachable; HTTP 429 means rate limiting, so wait before refreshing. A proxy may be needed if pages load slowly.
- **Downloads temporarily show zero:** some list endpoints omit download counts; the app fills them from details and may show cached data or zero first.
- **RAR, 7Z or ZIPX extraction fails:** make sure `WinUI3/Tools/7z.exe` and `7z.dll` weren't removed or quarantined, and check for encryption, damage or missing volumes.
- **A deployed Mod shows as not deployed again:** deployment is a toggle; a second activation removes an existing same-named folder.
- **No preview appears:** name the image `preview.png` or `cover.jpg`, or drag it onto the preview area.
- **The game ignores shortcut keys:** Endfield needs the manager to run as administrator; see [Shortcut panel troubleshooting](./Shortcut-Panel.md#troubleshooting).
- **An app update fails:** make sure the folder is writable, the ZIP is complete and the app isn't running inside an archive. The updater rolls back; if needed, extract the new release to a new folder and migrate your backed-up configuration.

## 14. Safety and usage boundaries

- The tool contains no game files or Mod content. Third-party Mods and loaders may lead to account penalties or bans.
- It does not bypass payments, subscriptions, logins, permission checks, author restrictions or platform rules.
- Detection, translation and automatic extraction are aids; the original author page is authoritative. Inspect and scan unknown Mods first.
- Review screenshots, configuration and diagnostics for personal paths, accounts or credentials before sharing.

**Feature status:** directory-link deployment, loader state restore and combination presets are verified, stable features (the 4.8.5 fix for turning off junction-deployed Mods is not yet confirmed in a real game); variant file import still needs a real exported file; F10 hot apply of state slots is a stable feature; online auto-translation remains experimental. Not yet confirmed in a real game: XXMI launches, click-through in full screen, automatic contrast, restoring Default slots and importing a shared preset. For EFF, enabling converted Mods as links and reading them again was checked in the game; using EFF and EFMI at the same time was not. Known issue: after clicking a switch on the overlay with Alt held, the pointer does not always go back to where it was.

Source code, issues and full release history: <https://github.com/uyujkk/Integrated_Mod_Manager>

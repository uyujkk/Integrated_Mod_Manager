<div align="center">
  <img src="./src/WinUI3/Assets/AppIcon.png" width="96" alt="Integrated Mod Manager icon">
  <h1>Integrated Mod Manager</h1>
  <p>A WinUI 3 app for organizing, switching, browsing, and updating mods on Windows 10/11</p>

  [![Build and Test](https://github.com/uyujkk/Integrated_Mod_Manager/actions/workflows/build-and-test.yml/badge.svg)](https://github.com/uyujkk/Integrated_Mod_Manager/actions/workflows/build-and-test.yml)
  [![Latest Release](https://img.shields.io/github/v/release/uyujkk/Integrated_Mod_Manager?display_name=tag&sort=semver)](https://github.com/uyujkk/Integrated_Mod_Manager/releases/latest)
  [![Downloads](https://img.shields.io/github/downloads/uyujkk/Integrated_Mod_Manager/total?label=downloads)](https://github.com/uyujkk/Integrated_Mod_Manager/releases)
  [![License](https://img.shields.io/github/license/uyujkk/Integrated_Mod_Manager)](./LICENSE)
  [![Platform](https://img.shields.io/badge/platform-Windows%20x64-0078D4)](#requirements)
  [![Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20Development-FF5E5B?logo=ko-fi&logoColor=white)](https://ko-fi.com/uyujkk)
  [![Discord](https://img.shields.io/badge/Discord-Join%20the%20Community-5865F2?logo=discord&logoColor=white)](https://discord.gg/G9nszEQgrV)

  [中文](./docs/README.zh-CN.md) · **English**

  [Download Latest](https://github.com/uyujkk/Integrated_Mod_Manager/releases/latest) ·
  [Quick Start](./docs/guides/en/Quick-Start.md) ·
  [Full Guide](./docs/guides/en/User-Guide.md) ·
  [Changelog](./docs/releases/CHANGELOG.md) ·
  [Screenshots](#interface-preview) ·
  [Report an Issue](https://github.com/uyujkk/Integrated_Mod_Manager/issues/new/choose) ·
  [Discord](https://discord.gg/G9nszEQgrV)
</div>

> [!NOTE]
> **v5.2.1 is out.** In an EFF repository, EFMI Mods from the Online page are converted right after the download, the header of the Repositories page follows a switch, and the animations are softer. **Since 5.2:** large downloads are faster and go on where they ended, and characters no longer disappear when EFF presets change. **EFF for Endfield, since 5.1:** EFF Mods get a repository of their own, and a plugin turns EFMI Mods into EFF ones; your EFMI repository works as before. If you still use 4.9.0 or earlier, please upgrade soon: 4.9.1 and later fix problems that could delete the wrong files. [Release notes](docs/releases/v5.2.1.md) · [Download](https://github.com/uyujkk/Integrated_Mod_Manager/releases/latest) · [Version history](#version-history)

> [!IMPORTANT]
> This is an unofficial fan-made tool. It is not affiliated with, endorsed by, authorized by, or sponsored by XXMI, any game publisher, or any related developer. Follow the rules of the relevant game, platform, and mod author.

## Overview

Integrated Mod Manager keeps your game Mods in order: it enables and swaps them, downloads and updates them, and switches them while you play. The current stable version is [v5.2.1](https://github.com/uyujkk/Integrated_Mod_Manager/releases/tag/v5.2.1).

- **In order:** each game has a repository of its own, sorted by character, with pictures, tags, source links and key notes.
- **Switching while you play:** an always-on-top overlay or a wheel changes Mods, outfits, presets and state slots without leaving the game.
- **Finding and updating:** browse GameBanana, download into the right folder, and check your Mods for new versions.
- **Endfield:** both ways of loading Mods, EFMI and EFF, and a built-in way to start the game. See [Endfield: EFMI and EFF](#endfield-efmi-and-eff).

Mods are copied to the folder the game reads, or linked there, and your library stays as it is. Copies are backed up before they are replaced or removed, so you can go back. New here? Start with the [Quick Start](./docs/guides/en/Quick-Start.md).

The application, launcher, updater and Developer Tools use version **5.2.1** (`5.2.1.0`). The tool is maintained by `uyujkk`. The Bandizip extraction fallback was contributed by [CaramelizedCUDA](https://github.com/CaramelizedCUDA). The earlier [4.0-beta](https://github.com/uyujkk/Integrated_Mod_Manager/releases/tag/v4.0-beta) remains archived separately.

## Interface Preview

Screenshots come from an isolated copy of the published 5.2.0 build with made-up data: an EFMI and an EFF repository of Endfield with sample characters and Mods, sample state slots and combination presets, sample tracked Mods and download history, and the Online page in its offline sample mode. The Mods' pictures are generated, nothing is requested from the network, and a stand-in answers for the converter. No game, loader or real Mod is shown. See [how they were captured](./docs/assets/screenshots/README.md).

**Dashboard** — the navigation starts folded to its icons and is opened here. After a first install, the First steps card at the top ticks off the first tasks and takes you to each one; below are the current repository (click its name to switch), quick actions as cards, the paths in one section, the characters and all repositories.

![Dashboard with the navigation opened: the First steps card with three of five tasks done, the active repository and the quick-action cards](./docs/assets/screenshots/dashboard-v5.2.0.png)

**Mod workspace** — characters on the left, with **All characters** on top; an Endfield repository has an **EFF** or **EFMI** menu in the command bar; the selected character's heading has its avatar, rename, open folder and Several at once; the Mods show size and deploy state, filtered by All Mods / Deployed only / Not deployed, under a command bar; the details show the preview, source link, folder, tags and size, with the red Remove from target button.

![Mod workspace of an EFMI repository: three sample characters under All characters, the four Mods of the chosen one with size and deploy state, and the details of Summer dress](./docs/assets/screenshots/repository-v5.2.0.png)

**Search (Ctrl+K)** — by default the search opens like a start screen: a tile for every feature, grouped by page, the main ones wide with their place on them. It opens from the bottom-left, the tiles coming in column by column over a blurred backdrop. Pointing at a tile shows where it is; the first time you pick one it takes you there and outlines it, and after that a pick uses the feature directly. Tab moves between groups. Typing searches features (also by another word for them), pages, characters and Mods.

![The search as a start screen: tiles for every feature grouped by page, the main ones wide with their place, and a line that says where the pointed-at feature is](./docs/assets/screenshots/feature-search-v5.2.0.png)

**Online** — browse by category and character, search, sort and filter; each card shows the picture, character, author and counts, with Save for later, source page and download. For Endfield each card says whether the Mod is for EFF or EFMI. The details drawer has Save author and All works by …, and **Download and Convert to EFF** for an EFMI Mod once the conversion plugin is installed.

![Online page in sample mode with the details drawer open: category tabs and subcategory chips, the character list, sample Mod cards marked EFF or EFMI, and the drawer with Save author, Download Latest Archive, Download and Convert to EFF and Save for later](./docs/assets/screenshots/online-details-v5.2.0.png)

**Convert** — with the plugin, turns EFMI Mods into EFF ones: tick them in the list, choose the options and follow the step, the time and the log. The originals stay as they are. Mods that an earlier version of the plugin converted can be renewed together.

![Convert page: the EFMI Mods of all sample characters with check boxes, the conversion that is running with its step and log, and the options](./docs/assets/screenshots/convert-v5.2.0.png)

<p align="center">
  <img src="./docs/assets/screenshots/state-slots-v5.2.0.png" width="260" alt="State Slots tab: the Everyday slot marked current with its update and rename buttons and its two saved values">
  &nbsp;
  <img src="./docs/assets/screenshots/overlay-mods-v5.2.0.png" width="230" alt="Overlay, Mods page: the Mod, the game window, sending and character recognition; the tabs Mods, Presets and Keys; outfits, undo, previous and next; the character's Mods with their pictures, one of them enabled">
  &nbsp;
  <img src="./docs/assets/screenshots/overlay-wheel-v5.2.0.png" width="330" alt="Selection wheel over a game: Mods and outfits of the character around the middle, one of them marked, small pictures at the rim for the presets of a Mod">
</p>

**State slots** — save a Mod's persistent values as named slots; the buttons beside the list update or rename a slot, and More… writes it as the Mod's defaults (with backups), imports a variant file and snapshots the whole `d3dx_user.ini`. **Overlay and wheel (5.0)** — over the game: enable, replace and undo Mods with pictures on **Mods**, switch slots and save presets on **Presets**, send keys on **Keys**; or hold a key and choose on the wheel. The overlay remembers its place on each display, snaps to edges and shrinks to one row or a ball.

**Mod shortcut panel** — one column of cards: the Mod, the target window and input, a status bar, the Mod's key bindings (folded at first), then the overlay and its settings.

![Shortcuts page: the Mod, window and input cards, the status bar, and the folded cards for key bindings, the overlay, more hotkeys, its appearance and state slots](./docs/assets/screenshots/shortcut-panel-v5.2.0.png)

<details>
<summary>Plugins, combination presets, Updates, Settings and Storage</summary>

Plugins: optional extras to install, update, clean up and remove. The app works the same without them.

![Plugins page: EFMI Mods to EFF with its description, credit, installed version and the space its downloads take](./docs/assets/screenshots/plugins-v5.2.0.png)

Combination presets: save a Mod set with persistent values, review its members, restore it with a preview, share it without Mod files, or export and install a combination bundle.

![Combination presets: three sample presets, the selected preset's Mods and saved-value counts, and Save & Restore](./docs/assets/screenshots/combination-presets-v5.2.0.png)

The Updates page has a status area with Check Now and three views: Mod updates (each row with open folder, open page and More), Download history, and Install and recovery.

![Updates page: the status area, the three views and three sample tracked Mods](./docs/assets/screenshots/updates-v5.2.0.png)

Settings uses cards, in two columns on wide windows: appearance and language (including the search style) on the left; app updates, project links and diagnostics on the right. **Storage** shows how much backups and caches take, and cleans them up one by one.

![Settings page: appearance and language with the search style, app updates, the project link and the repository's online category](./docs/assets/screenshots/settings-v5.2.0.png)

![Storage in the settings: a coloured bar with the share of older Mod versions, install backups, app update backups, the online cache and conversion data, and each of them below with its size and Clean up](./docs/assets/screenshots/settings-storage-v5.2.0.png)

</details>

Guides: [user guide](./docs/guides/en/User-Guide.md) · [shortcut panel and overlay](./docs/guides/en/Shortcut-Panel.md) · [state slots](./docs/guides/en/State-Slots.md) · [combination presets](./docs/guides/en/Combination-Presets.md)

## Endfield: EFMI and EFF

> [!WARNING]
> **Your account may be banned.** EFMI and EFF both make the game load third-party files, and EFF's author warns of bans too. Nothing in this app, no check and no successful start makes them safe. Try them with a spare account first, and do not use them with an account you cannot afford to lose.

Endfield has two ways of loading Mods, and a Mod made for one does not work in the other. The manager keeps them in separate repositories.

| | EFMI | EFF |
| --- | --- | --- |
| Starts the game with | DX11 | Vulkan or DX11 |
| Frame generation and newer display technology | not with DX11 | with Vulkan, on a graphics card that supports it |
| Choose it when | your Mods are EFMI Mods and you are content with them | you want Vulkan, or a Mod exists for EFF only |
| In the manager | choose **Arknights: Endfield** for a new repository | choose **Endfield · EFF** for a new repository; EFF can be installed there |

- **EFF supports Vulkan**, so DLSS Frame Generation and other newer display technology can be used. That needs a graphics card with support for it (an RTX 40 or newer for DLSS Frame Generation); on such a card the game usually runs without noticeable stutter. The first start is slower while shaders are compiled, and DX11 is there for cards on which Vulkan crashes or stutters.
- **By default only one of the two is in use.** Enabling a Mod on one side asks before it disables the other, and you can switch back later.
- **EFMI Mods can be converted to EFF.** Install the plugin on the **Plugins** page, then open **Convert**, pick Mods and follow the progress. EFMI Mods on the Online page can also be downloaded and converted in one go. The first conversion downloads about 330 MB, or about 100 MB when Blender 5.2 is installed already. Your Mods stay as they are. A conversion can lose parts or switches, so look at the result in the game. The conversion is done by [Endfield Studio](https://github.com/Arborsm/Endfield-Studio) by Arborsm.

More in the [user guide](./docs/guides/en/User-Guide.md) and the [known issues](./docs/releases/v5.1.0.md#known-issues).

## What's New in 5.2

- **Download and convert:** with the conversion plugin installed, an EFMI Mod on the Online page is downloaded and converted to EFF with one click, also in a batch.
- **Converted Mods renewed in bulk:** Mods that an earlier version of the plugin converted are marked and can be converted again and replaced together. Switch settings and saved values are kept, and the earlier version is backed up.
- **Faster downloads that go on where they ended:** large files come in parts, a stalled connection is replaced, and a download that failed or was cut off by closing the app continues from there.
- **Characters stay when EFF presets change:** a preset or state slot for the character on screen no longer builds the model again.
- **Storage:** the settings show what backups and caches take and clean them up one by one.

**5.2.1** converts EFMI Mods by itself when they are downloaded in an EFF repository, refreshes the header of the Repositories page after a switch, and makes the page and navigation animations softer ([notes](./docs/releases/v5.2.1.md)).

Known issue: converted Mods have no physics for hair and cloth for now.

[5.2.0 release notes](./docs/releases/v5.2.0.md) · [Verification scope](./docs/verification/v5.2.0.md)

## What's New in 5.1

- **EFF repositories for Endfield:** EFF is another way to load Mods in Endfield. Choose **Endfield · EFF** for a new repository, where EFF can be installed and updated in one step. It stays apart from EFMI, only one of the two is in use by default, and you are asked before switching.
- **EFMI Mods to EFF:** a plugin converts one Mod or many. The **Convert** page shows the step, the progress and the log, and suggests another option when a conversion fails. An AI tool on your computer that supports MCP can help with errors; this is off by default.
- **Online cards name the loader:** Endfield Mods are marked EFF or EFMI, with a warning before one goes to the wrong repository; the **EFF zone** gathers the EFF ones.
- **Repositories page:** more fits on it, with a list of all characters and three cover sizes.
- **In the game:** the overlay's switches also work while Alt is held, and with EFF it has a page with the frame rate.
- **Start as administrator:** turned on in Settings, the manager no longer has to be restarted by hand for Endfield.
- **Copies keep your settings:** the .ini files you changed are kept when a Mod is disabled and put back when it is enabled again, in every game.
- **Fixes:** scroll bars no longer cover buttons, the Online page no longer goes blank when the category changes, the Repositories page stays still during a refresh, and the Downloads list no longer closes itself.

**5.1.1** fixes downloads for a new character that went into the repository's root, and converts several Mods in one folder one by one ([notes](./docs/releases/v5.1.1.md)).

Known issue: after clicking an EFF switch with Alt held, the pointer sometimes does not go back to where it was.

[5.1.0 release notes](./docs/releases/v5.1.0.md) · [Verification scope](./docs/verification/v5.1.0.md)

## Version History

| Version | Highlights | Notes |
| --- | --- | --- |
| **5.2.1** | EFMI Mods converted by themselves when downloaded in an EFF repository, a Repositories header that follows a switch, softer animations | [5.2.1](./docs/releases/v5.2.1.md) |
| **5.2.0** | One-click download and conversion to EFF, converting again in bulk, downloads in parts that resume, a Storage section, characters that stay when EFF presets change | [5.2.0](./docs/releases/v5.2.0.md) |
| **5.1.1** | Folders for new characters fixed, several Mods in one folder converted to EFF | [5.1.1](./docs/releases/v5.1.1.md) |
| **5.1.0** | EFF repositories for Endfield, a Plugins page with EFMI to EFF conversion, loader marks on Online cards, copies that keep changed settings | [5.1.0](./docs/releases/v5.1.0.md) |
| **5.0.0** | Switching Mods in the game: an overlay with three pages, a selection wheel, automatic refresh, outfits, random Mods, four overlay styles and a ball | [5.0.0](./docs/releases/v5.0.0.md) |
| **4.9.1** | Important security update: deletes, undo and combination restores act only on confirmed folders, failures keep files and records whole, settings are no longer emptied, interrupted app updates are put back | [4.9.1](./docs/releases/v4.9.1.md) |
| **4.9.0** | Character recognition in the overlay (new), larger overlay pictures and a tour, better Mod previews, batched update checks | [4.9.0](./docs/releases/v4.9.0.md) |
| **4.8.11** | Smoother Online page, Mod details without waiting for translation, Repositories usable during downloads, no false 3DMigoto conflicts, Endfield Mod compatibility check | [4.8.11](./docs/releases/v4.8.11.md) |
| **4.8.10** | Network proxy setting (system, your own or none) with a connection test | [4.8.10](./docs/releases/v4.8.10.md) |
| **4.8.9** | Online sort by update time fixed, complete Zenless Zone Zero character list, Kay and Mimino, A–Z character sort | [4.8.9](./docs/releases/v4.8.9.md) |
| **4.8.8** | Per-user exe installer, smaller ZIP, soft edges and short page transitions | [4.8.8](./docs/releases/v4.8.8.md) |
| **4.8.7** | Windows 11 tiles in the feature search, opening from the bottom-left | [4.8.7](./docs/releases/v4.8.7.md) |
| **4.8.6** | Easier-to-find features: buttons for right-click actions, a search over every feature, First steps | [4.8.6](./docs/releases/v4.8.6.md) |
| **4.8.5** | Mods deployed with directory junctions can be turned off again | [4.8.5](./docs/releases/v4.8.5.md) |
| **4.8.4** | Online filter chips, clearer buttons and categories | [4.8.4](./docs/releases/v4.8.4.md) |
| **4.8.3** | Faster startup, Developer Tools as a separate download | [4.8.3](./docs/releases/v4.8.3.md) |
| **4.8.2** | Redesigned overlay, liking Mods on GameBanana, faster page switching | [4.8.2](./docs/releases/v4.8.2.md) |
| **4.8.1** | GameBanana categories, sorting across pages | [4.8.1](./docs/releases/v4.8.1.md) |
| **4.8.0** | Every page redesigned, five data-safety fixes | [4.8.0](./docs/releases/v4.8.0.md) |
| **4.7** | Preset pictures, overlay looks, sharing presets, other games, Default slots; 4.7.1–4.7.3: .NET 8 updater, sturdier character lists, Russian interface | [4.7.0](./docs/releases/v4.7.0.md) · [4.7.3](./docs/releases/v4.7.3.md) |
| **4.6** | Every page redesigned, Ctrl+K command palette; 4.6.1: Default slots for new Mods | [4.6.1](./docs/releases/v4.6.1.md) · [4.6.0](./docs/releases/v4.6.0.md) |
| **4.5** | Character avatars, several Mods per character, single-Mod state slots, F10 hot apply | [4.5.2](./docs/releases/v4.5.2.md) · [4.5.0](./docs/releases/v4.5.0.md) |
| **4.4** | Mod shortcut panel and overlay, following the active character, long-path updates | [4.4.0](./docs/releases/v4.4.0.md) |
| **4.3** | Integrated Endfield launch, INI conflict warnings, Mod update notifications | [4.3.1](./docs/releases/v4.3.1.md) |
| **4.2** | Download task center, saved authors, batch tags and saved filters | [4.2.0](./docs/releases/v4.2.0.md) |
| **4.1** | Portable combination bundles, faster repository scanning | [4.1.0](./docs/releases/v4.1.0.md) |
| **3.9** | Redesigned interface, Bandizip fallback by [CaramelizedCUDA](https://github.com/CaramelizedCUDA) ([PR #4](https://github.com/uyujkk/Integrated_Mod_Manager/pull/4)), standalone Developer Tools | [3.9.5](./docs/releases/v3.9.5.md) |

Full history: [Changelog](./docs/releases/CHANGELOG.md).

<details>
<summary>Details for 4.5–5.0</summary>

### What's New in 5.0

- **Switching Mods in the game:** the overlay has the pages **Mods**, **Presets** and **Keys**. It enables, disables, replaces and steps through Mods, brings back the original look and undoes, with the main window's checks and backups.
- **Selection wheel:** hold a key, choose a Mod, an outfit or one of a Mod's presets around the mouse, and release. Side buttons of the mouse work too.
- **Seeing the change:** in Endfield the game can refresh itself, and with the loader keeping its compiled shaders a switch went from several seconds to about one (on one computer).
- **Outfits and random Mods:** save a character's clothes, weapons and effects as one set; switch to a random Mod, or let one come on a timer, at the start or when a character comes into the field.
- **Looks:** the styles Industrial, Frosted glass, Refined and Heavy sci-fi, a wheel you can see through, and an overlay that shrinks to one row or to a ball.
- **Character recognition:** in Endfield the squad bar says who is controlled, with no region to select; elsewhere the name is read first and pictures are compared after that. It is faster, works on HDR displays and can be locked.

[5.0.0 release notes](./docs/releases/v5.0.0.md) · [Verification scope](./docs/verification/v5.0.0.md)

### What's New in 4.9

- **Character recognition (new, not yet checked in a real game):** turn on **Recognise character** in the overlay and choose a region where the game shows the character. Use **Remember character** to save a reference picture, or let Windows' own text recognition read the name; the overlay then switches to that character's Mod.
- **Overlay:** with pictures on, it widens and shows 150×200 slot cards, and new preset pictures are saved at 1280 pixels. The first open shows a tour that marks core and common parts.
- **Feature search:** tiles and results mark core and common features, and a **Close** button sits beside the search box.
- **Mod previews:** texture maps are no longer taken for previews; a Mod installed from the Online page keeps up to 8 GameBanana screenshots, a local Mod without a preview can fetch them, and several previews can be browsed with **Set as cover**.
- **Updates and folders:** tracked Mods are checked for updates 25 at a time; category folders no longer stop character folders from being created automatically, and up to 4 levels of single-folder wrapping are removed from new archives.

[4.9.0 release notes](./docs/releases/v4.9.0.md) · [Verification scope](./docs/verification/v4.9.0.md)

### What's New in 4.8

- **4.8.11:** The Online page is smoother: requests use compression and give up a connection after 10 seconds, at most 6 images download at once with the large preview in details first, recent images stay in memory, and an archive download that receives nothing for 45 seconds fails instead of hanging. Mod details open with the original text and the translation follows; when the translation service cannot be reached, the first failure stops the rest. While online Mods download, the Repositories page keeps working, a finished download no longer jumps to its character, and the character list keeps its scroll position. Turning on several 3DMigoto Mods that share generic file names such as `merged.ini` no longer asks to confirm a conflict. In an Endfield repository, **Check Endfield Mod compatibility** lists Mods that need a newer EFMI or XXMI DLL, use the old matching form or miss RabbitFX, without changing any file.
- **4.8.10:** Settings › Network chooses how the app reaches the internet: **Use the system proxy** (the default, as before), **Use this proxy** with `http://host:port` or `socks5://host:port` (no user name or password), or **No proxy**. It covers the Online page and its images, app updates, character lists, translations and Mod downloads, applies from the next request, and reaches the GameBanana page the next time it opens. **Test connection** tries GitHub, GameBanana and the official Endfield site and shows the time or the reason for each.
- **4.8.9:** Sort by updated time on the Online page asks GameBanana for the latest-modified order, so it no longer leaves Mods out (Endfield's Skins › Enemies showed none of its two) and follows the dates on the cards. Endfield's character list gains Kay and Mimino, and a list cached earlier picks up characters added to the built-in list. An **A–Z** button beside Browse by character sorts the characters by name (pinyin in Chinese) and is remembered; favorites stay first. The rail's All Skins entry is gone, since All among the subcategory chips shows the same Mods. Zenless Zone Zero's character list is complete again after GameBanana grouped three of its characters.
- **4.8.8:** An installer, `Integrated_Mod_Manager-Setup-v4.8.8.exe`, besides the portable ZIP: it installs for your Windows account only, without administrator rights, refuses Program Files (the app writes to its own folder), cleans up files an older version had, and uninstalls from Windows Settings › Apps while keeping settings, caches, backups and logs. The ZIP is about 38 MB instead of 46.5 MB: it carries only the start guide, the licensing notes and the current release notes, and the guides stay online. Scrolling areas fade out at an edge with more content, pages and views come in with a short fade and rise (off with reduced motion), widened scroll bars get a light track, and wide rows of the Online list line up their stats in columns.
- **4.8.7:** The feature search keeps its start screen with Windows 11 tiles: translucent cards with a page-coloured icon over a thin acrylic backdrop. It opens from the bottom-left corner, the tiles sliding in column by column (composition animations, tiles built ahead of time). The first pick of a feature shows where it is; after that a pick uses it (presses the button, opens the group or list, switches the view), while features that change data only get the focus. Tab moves between groups, and the guide ring waits for folded groups and follows the page.
- **4.8.6:** Features are easier to find. Actions that were only in right-click menus have buttons (the selected character's avatar, rename, folder and Several at once; save for later and save author on the Online page; an open-folder button on each Updates row). The search (Ctrl+K) knows 82 features with where they are; by default it opens like a start screen of tiles grouped by page, and picking one takes you to the place and outlines it (Settings › Search style switches to a brief list). The dashboard's First steps card ticks off the first tasks; each page shows one tip the first time; the ? in the title bar opens the guide for the page.
- **4.8.5:** Mods deployed with directory junctions can be turned off again: only the junction is removed, and a same-named link that points somewhere else asks first. When the repository folder is itself a junction or symbolic link, turning Mods off, switching Mods for the same character and combination presets recognise the manager's own links. The Windows App SDK moves to 1.7.260224002.
- **4.8.4:** the Online page shows a row of chips under the search box whenever something narrows the list (the match count, then one chip per filter with ✕ to remove it, and Clear all, which also resets the category and sort); the filter button reads "Show: All on page ▾" and turns accent while it filters, the ☆ and ⚙ buttons are labelled Authors & saved and Download options, and the sort box shows a dot when it isn't on hotness; every toolbar and paging button has a tooltip and an accessible name; subcategories are chips with All first and ‹ › arrows when they overflow, and a narrow window folds the categories into a drop-down.
- **4.8.3:** the Mod workspace and the Online page are created the first time you open them, so the app starts faster when it opens on another page (1,030 → 900 ms on the Dashboard with the test data); the first visit to the Mod workspace takes about 80 ms longer once. The Developer Tools are a separate download with every release (`Integrated_Mod_Manager_Developer_Tools-v4.8.3.zip`) and open from Settings → Diagnostics and Issue Report or the command palette. Installing, downloads, presets, state slots, shortcuts, the overlay, updates and the tray moved out of the main window into their own parts with no data format changes, each move pinned by new UI tests (121 now, 79 in 4.8.2).
- **4.8.2:** a redesigned in-game overlay (title bar with a status dot, target window and send switch in the overlay, key caps, a height that follows the content, a place remembered per display, snapping, a ⋯ menu, the app's theme); a heart button in a Mod's details that opens its GameBanana page inside the manager to like it, with a Settings card to clear that sign-in; Settings groups that stay put when a card opens; a Join the Discord server button in What's New and the release notes; and faster page switching (going back to Online draws its first frame in 53–73 ms instead of 141–188 ms).
- **4.8.1:** GameBanana categories and subcategories on the Online page, sorting across pages by likes, downloads and last updated, and fixes for an Online reload loop and a black area after drag-to-maximize.
- **A new interface:** a navigation pane with a search box in the title bar (Ctrl+K), the Dashboard and Settings as cards, a Mod workspace with a command bar, resizable columns and a details drawer, an Online page with a wider drawer and clear loading, empty and error states, an Updates page in three views, Shortcuts as one column of cards, and dialogs whose buttons name their action, with red buttons for destructive ones.
- **Data safety:** fixes for turning a single Mod on or off when the source and target overlap, the preset picture cleanup at startup following a link, deleting a Mod while the loader folder is unavailable, copy-mode preset restores deleting a same-named folder, and a character rename leaving links and saved paths behind. All five are in 4.7.3 and earlier.
- **Faster start:** four pages are created when first opened, so the app starts about 80–120 ms faster.

[4.8.11 release notes](./docs/releases/v4.8.11.md) · [4.8.10 release notes](./docs/releases/v4.8.10.md) · [4.8.9 release notes](./docs/releases/v4.8.9.md) · [4.8.8 release notes](./docs/releases/v4.8.8.md) · [4.8.7 release notes](./docs/releases/v4.8.7.md) · [4.8.6 release notes](./docs/releases/v4.8.6.md) · [4.8.5 release notes](./docs/releases/v4.8.5.md) · [4.8.4 release notes](./docs/releases/v4.8.4.md) · [4.8.3 release notes](./docs/releases/v4.8.3.md) · [4.8.2 release notes](./docs/releases/v4.8.2.md) · [4.8.1 release notes](./docs/releases/v4.8.1.md)

### What's New in 4.7

- **Preset pictures:** optional screenshots when saving from the overlay, thumbnails for slots and combination presets, framing a character, and switching slots by picture.
- **Overlay:** element backing and text shadow, compact view, click-through, Clear, Balanced and Minimal looks, and optional automatic contrast.
- **Share a preset** as a small file without Mod files; importing applies only the Mods the other person has.
- **Other games:** a first install picks the language and the game; Genshin Impact, Honkai: Star Rail and Zenless Zone Zero start through XXMI.
- **Default slots** for every Mod, slot saves that leave out menu state, a loader auto-save setting, and **batch actions** (add to a preset, copy, export as a bundle, delete).

- **4.7.1:** the updater is built with .NET 8, so antivirus engines no longer flag it.
- **4.7.2:** online character lists retry stalled requests and fall back to the game's wiki.
- **4.7.3:** the interface is available in Russian (Settings → Language).

[4.7.0 release notes](./docs/releases/v4.7.0.md) · [4.7.1](./docs/releases/v4.7.1.md) · [4.7.2](./docs/releases/v4.7.2.md) · [4.7.3](./docs/releases/v4.7.3.md) · [Verification scope](./docs/verification/v4.7.3.md)

### What's New in 4.6

- **Every page redesigned:** a collapsible navigation, a Ctrl+K command palette over pages, characters and Mods, and downloads at the foot of the navigation.
- **Mod repository:** rows with thumbnails, tags, key counts, size and deploy state, state filters, an editable details table, and setup steps for a new repository.
- **Online, shortcuts and settings:** one card style with a details drawer; key-cap bindings with collapsible modules; a two-column settings overview with a follow-Windows theme.
- **Updates:** the page fills the window; tracked Mods and download history are compact lists with filters and search.
- **4.6.1:** new Mods get a Default slot; the overlay can save from an unchanged file; Settings lists the feedback QQ group 1041384622; layout fixes.
- Local preview builds no longer turn off app update checks. Coming from one? See [getting update checks back](./docs/releases/v4.6.0.md#getting-update-checks-back-after-a-local-preview).

[4.6.1 release notes](./docs/releases/v4.6.1.md) · [4.6.0](./docs/releases/v4.6.0.md) · [Verification scope](./docs/verification/v4.6.1.md)

### What's New in 4.5

- **Character avatars:** an `.imm_avatar.*` or `avatar.*` image in the character folder, a bound character, or the catalog character with the same name. New characters reach the list within a day.
- **Several Mods per character:** one Mod per character by default; turn on multi-select per character.
- **Single-Mod state slots:** several named value sets per Mod; write a slot as the Mod's defaults (with backups), import a variant file (unverified), or snapshot the whole `d3dx_user.ini`.
- **F10 hot apply:** restore a slot while the game runs, or switch slots from the overlay.
- **4.5.1:** name and save a single-Mod preset from the overlay.
- **4.5.2:** the overlay sends F10 before saving and saves only once the loader has written; a Refresh button and automatic refresh after Mod changes; faster Mods with many bindings; directory links, loader state restore and combination presets are no longer experimental.
- The game window is selected automatically; restoring a maximized window shrinks it to 80% of the screen.

[4.5.2 release notes](./docs/releases/v4.5.2.md) · [4.5.1](./docs/releases/v4.5.1.md) · [4.5.0](./docs/releases/v4.5.0.md)

</details>

## Core Features

| Feature | Description |
| --- | --- |
| Navigation and command palette | A collapsible navigation; Ctrl+K searches the pages and the current repository's characters and Mods; download progress at the foot of the navigation |
| Multiple repositories | Keep separate paths and online categories for different games or XXMI setups |
| Local mod switching | Browse, search, copy, remove, create, rename, and delete two-level mod folders |
| Character avatars | Show an avatar for each character folder; use your own image or bind the folder to a catalog character |
| Several Mods per character | Keep one Mod enabled per character by default, or allow several for chosen characters |
| Single-Mod state slots | Save named sets of a Mod's persistent values; restore them, write them as Mod defaults, or snapshot `d3dx_user.ini` |
| Mod shortcut panel | Click a Mod's INI key bindings to send them to the game, from the main window or an always-on-top overlay that can follow the active character, save presets and hot-switch slots |
| Switching in the game | Enable, replace, shuffle and undo Mods in the overlay, or choose on a wheel while holding a key; in Endfield the game can refresh itself afterwards |
| EFMI and EFF for Endfield | A repository for each, EFF installed and updated in the app, and one side paused while the other is in use |
| Converting Mods | An optional plugin makes EFF Mods from EFMI ones, in a batch and with a log, or right after a download from the Online page; after an update of the plugin, converted Mods can be converted again and replaced in bulk |
| Outfits | Save a character's clothes, weapons and effects as one set and put it on in one step; add pictures and stars, or export it for others |
| Directory junctions | Let the loader and library share one mod directory; with single selection, enabling a Mod replaces the previous link for that character |
| Archive import | Import ZIP, 7Z, RAR, ZIPX, CAB, TAR, and common compressed stream formats |
| Previews and notes | Store an image, source link, shortcut keys, and action descriptions for each mod |
| Repository workspace | Switch between a file list and cover gallery; rows show thumbnails, tags, key counts, size and deploy state, with state filters, an editable details table and setup steps for a new repository |
| Combination and state presets | Save enabled Mod sets with numeric persistent values; restore the set, then matching `d3dx_user.ini` values |
| Portable combination bundles | Export selected saved presets with Mod files; validate, preview, install and optionally restore them in another repository |
| Online mod browser | Browse GameBanana entries, filter by character, view details, and download and extract mods; Endfield Mods are marked EFF or EFMI |
| Configuration profiles | Save and apply complete enabled-mod setups without touching unknown target folders |
| Installation safety | Detect file conflicts and create restorable backups for copy, remove, and profile operations |
| Download task center | Monitor downloads from the navigation; large files come in parts and go on where they ended; filter the download history by outcome, retry failures and open output folders |
| Storage | See what older Mod versions, backups, the online cache and conversion data take, and clean them up one by one |
| Updates and diagnostics | Check mod and app updates (tracked Mods filter by status), roll back failed updates, and export sanitized diagnostics |
| Languages and accessibility | Chinese, English and Russian, light/dark or follow Windows, high contrast, keyboard navigation, and display scaling |

## Download and Run

1. Open the [latest GitHub Release](https://github.com/uyujkk/Integrated_Mod_Manager/releases/latest).
2. Pick one of the two downloads (`SHA256SUMS.txt` lists the SHA-256 of every download; before 4.8.9 each had its own `.sha256`):
   - **Installer** `Integrated_Mod_Manager-Setup-vX.X.X.exe`: run it. It installs for your Windows account only, without administrator rights, into `%LOCALAPPDATA%\Programs\Integrated Mod Manager` by default, and adds a Start menu entry. If the .NET 8 runtime is missing, it offers to open the download page. Remove it from Windows Settings > Apps; your settings, caches and backups in the folder are kept.
   - **Portable ZIP** `Integrated_Mod_Manager-vX.X.X.zip`: **fully extract** it into a writable folder (don't run it inside the archive), then run `IntegratedModManager.exe` from the extracted root folder.
3. Create or select a repository, then configure the mod storage folder, target folder, and optional launcher.

Both update themselves in the app the same way. The app keeps its data in its own folder, so it can't be installed under Program Files. The package no longer carries the manuals; its start guide links to them here.

`IntegratedModManager.exe` is the official launcher. The package temporarily retains `ModFolderCopier.exe` as a compatibility entry point for in-place updates from v3.8.5. The WinUI runtime is located at `WinUI3/ModFolderCopier.WinUI.exe`. Keep the release directory structure intact.

### SmartScreen Notice

The executables and the installer are not signed with a commercial code-signing certificate, so Windows SmartScreen may report an unknown publisher. Download only from this repository's Releases page, and do not disable Microsoft Defender to run the app. The source, build scripts, automated tests, and package verification flow are public in this repository.

## Quick Start

1. Create or select a repository on the Dashboard.
2. Set the Mod Storage Folder on the Dashboard to the root of a two-level mod directory.
3. Set the Target Folder to the Mods directory read by the game or mod loader.
4. Open the Repositories page (a **Get started** card lists any setup step still missing), select a first-level category, then select a second-level mod.
5. Double-click the mod or use the deployment action in Details to toggle it. Selecting a Mod or switching views does not deploy it.

If the target does not contain a folder with the same name, the app copies the complete mod. If it already exists, running the action again removes it from the target. Deleting the source mod from the repository is a separate action and requires confirmation.

### Recommended Folder Layout

```text
Mod Storage Folder
├─ Character or Category A
│  ├─ Mod A1
│  └─ Mod A2
└─ Character or Category B
   └─ Mod B1
```

The first level is a character, purpose, or other category. The second level contains the complete mod folders managed by the app.

## Documentation

| Document | Chinese | English |
| --- | --- | --- |
| Quick start | [快速上手](./docs/guides/zh-CN/快速上手.md) | [Quick Start](./docs/guides/en/Quick-Start.md) |
| Complete guide | [用户手册](./docs/guides/zh-CN/用户手册.md) | [User Guide](./docs/guides/en/User-Guide.md) |
| Shortcut panel and overlay | [快捷键面板与置顶浮窗](./docs/guides/zh-CN/快捷键与浮窗.md) | [Shortcut Panel and Overlay](./docs/guides/en/Shortcut-Panel.md) |
| State slots | [单 Mod 状态槽位](./docs/guides/zh-CN/状态槽位.md) | [Single-Mod State Slots](./docs/guides/en/State-Slots.md) |
| Combination presets | [组合预设与组合包](./docs/guides/zh-CN/组合预设.md) | [Combination Presets and Bundles](./docs/guides/en/Combination-Presets.md) |
| Browse and download | [浏览与下载](./docs/guides/zh-CN/浏览与下载.md) | [Browse and Download](./docs/guides/en/Browse-and-Download.md) |
| Endfield launch | [内置终末地启动](./docs/guides/zh-CN/终末地启动.md) | [Integrated Endfield Launch](./docs/guides/en/Endfield-Launch.md) |
| Older upgrade notes (archive) | [归档](./docs/guides/archive/) | [Archive](./docs/guides/archive/) |
| Release history | [Bilingual Changelog](./docs/releases/CHANGELOG.md) | [Bilingual Changelog](./docs/releases/CHANGELOG.md) |
| Cross-mod state experiments | [Current conclusions](./docs/research/跨Mod状态保存试验结论.md) | [Current conclusions](./docs/research/跨Mod状态保存试验结论.md) |
| Software structure | [软件结构](./docs/development/Software-Structure.md) | [Software Structure](./docs/development/Software-Structure.md) |
| Tests and builds | [Testing Guide](./docs/development/TESTING.md) | [Testing Guide](./docs/development/TESTING.md) |
| 4.1 source optimization | [源码优化记录](./docs/development/Source-Optimization-v4.1.md) | [Source Optimization Record](./docs/development/Source-Optimization-v4.1.md) |
| Contributions | [Contributing](./.github/CONTRIBUTING.md) | [Contributing](./.github/CONTRIBUTING.md) |
| Security | [Security Policy](./.github/SECURITY.md) | [Security Policy](./.github/SECURITY.md) |

## Requirements

- Windows 10 version 1809 or later; Windows 11 is recommended.
- 64-bit Windows (`x64`).
- Online browsing, translation, and update checks require a network connection.
- The release bundles the Windows App SDK but requires the .NET 8 x64 runtime. Regular users do not need the .NET SDK or Visual Studio.
- 7Z, RAR, ZIPX, and CAB prefer bundled or installed 7-Zip. If unavailable, the app uses an installed Bandizip's `bz.exe`, with Windows `tar.exe` checking paths and links before extraction.

## For Developers

Development requires Windows 10/11 x64, the .NET 8 SDK, Visual Studio 2022 or Build Tools 2022, MSBuild, Windows App SDK, and Windows SDK. The full workflow, with the rules for pull requests, is in [CONTRIBUTING.md](./.github/CONTRIBUTING.md).

```powershell
.\scripts\check-code-style.ps1      # .editorconfig rules, before test-all
.\scripts\test-all.ps1             # four test suites with coverage, WinUI x64 build, package
.\scripts\test-ui.ps1              # UI tests on the build test-all staged (needs an unlocked desktop)
```

- **UI tests** start the built app on synthetic data from `tests/TestData`; set `IMM_ONLINE_FIXTURES` (the UI tests do it for you) to answer every online request from local samples. See the [Testing Guide](./docs/development/TESTING.md).
- **Releases** are built by `.github/workflows/release.yml` from a version tag: tests, package, upgrade and rollback from the previous release, UI tests and a draft release with the app's ZIP, its installer and the Developer Tools' ZIP. See [Software Structure](./docs/development/Software-Structure.md) for the projects, data and flows, with diagrams.
- **Developer Tools** (`tools/DeveloperTools`) are a separate download with every release from 4.8.3 on (for older versions, build them with `scripts\build-developer-tools.ps1`): check copy records, state slots and links, read logs, see and clear caches, read a Mod's key bindings, compare translations, and export a sanitized diagnostic report. Extract `Integrated_Mod_Manager_Developer_Tools-vX.Y.Z.zip` into the app's folder, then open them from Settings → Diagnostics and issue report or the command palette (Ctrl+K). See the [Developer Tools README](./tools/DeveloperTools/README.md).

## Data and Security

- Repository paths, interface settings, and online caches remain on the local computer and are not automatically uploaded by this project.
- Diagnostic reports exclude access credentials and sanitize user paths, but users should still review them before submitting.
- The app does not bypass payments, subscriptions, permissions, CAPTCHAs, or restrictions set by mod authors.
- Do not disclose local configuration files, personal paths, access tokens, or other sensitive information in issues, screenshots, or archives.
- Follow [SECURITY.md](./.github/SECURITY.md) when reporting a security issue.

## License and Notices

Source files are available under the [MIT License](./LICENSE), copyright `uyujkk`, except the integrated Endfield launch component in [`IntegratedModManager.EndfieldLaunch/`](./src/IntegratedModManager.EndfieldLaunch/), which is **AGPL-3.0-only** (derived from EndfieldBridge, endfield-nolauncher and Better-Endfield; see its [NOTICE](./src/IntegratedModManager.EndfieldLaunch/NOTICE.md)). Because the application includes that component, **release packages from v4.3.0 on are distributed as a whole under AGPL-3.0-only**; v4.2.0 and earlier remain MIT. See [LICENSING.md](./docs/LICENSING.md). Third-party components retain their own licenses; bundled 7-Zip files include their license text.

The tool does not include game files or mod content. Rights related to games, characters, images, mods, and third-party services belong to their respective owners.

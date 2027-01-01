# Combination Presets and Bundles

> For 5.1 and later; pictures from 5.2.0. [中文](../zh-CN/组合预设.md) · [User guide](./User-Guide.md)

A combination preset records **which Mods are enabled** in the current repository, optionally with those Mods' values from `d3dx_user.ini`. Restoring brings back the Mod set first, then writes the values. A bundle exports a preset together with its Mod files so it can be installed in another repository.

To keep several sets of values for **one Mod**, use [state slots](./State-Slots.md) instead.

![Combination presets: three sample presets under My Presets, the selected preset's Mods and saved-value counts in the middle, Save & Restore on the right; Export Bundle, Install Bundle, Share preset and Import shared preset above](../../assets/screenshots/combination-presets-v5.2.0.png)

## Saving a combination

Switch to **Presets** at the top of Repositories.

1. Deploy the Mods you want in the current repository.
2. To include values: set them up in game and press **F10** so the loader writes them.
3. Under **Save & Restore** on the right, check **Include d3dx_user.ini parameters when saving/updating** and select the `d3dx_user.ini` the loader actually uses.
4. Use **New Profile** at the bottom left to name and save it; the save button beside the preset's title (**Update Profile**) overwrites the selected one.

Turn state capture off to save only the enabled set. The left panel lists this repository's presets; the middle shows members and value counts.

**Batch** above the Mod list adds several Mods to a preset at once, and can export the selected Mods as a bundle (Mod files only). A selected preset can also have a picture: **Set preview** captures the game, uses an image file or clears it.

**Saving in game:** the overlay's **Save preset** sends F10 to the game window first and saves only after the loader has written (two matching reads); if nothing is written within 5 seconds, it asks whether to save from the existing file or cancel. Without a `d3dx_user.ini`, it saves the Mod set alone. See [Shortcut panel and overlay](./Shortcut-Panel.md).

## Restoring a combination

1. Close the game and loader.
2. Select a preset, choose **Preview and Restore** at the bottom right, and review the Mods to install or remove and the value changes.
3. On confirmation, recognized deployments are restored first, then matching numeric persistent values are written; other Mods' values stay as they are.

**What to restore** lets you restore only part of it:

- **Only the Mods, keep my values**: Mods are installed and removed, and the manager does not change `d3dx_user.ini`. For a newly enabled Mod the loader decides the values itself (what it saved for that Mod before, or the Mod's defaults).
- **Only the values, keep the Mods**: values are written only for the preset's Mods that are deployed now as this repository's Mods; a Mod that is not deployed is listed as skipped in the preview and is never installed, and nothing is disabled or relinked. The file is backed up first and put back if writing fails. This choice is off when the preset saved no values.

- With directory links, if the preset enables several Mods of a single-selection character, you are asked first.
- Unknown target folders, namespace conflicts, duplicate deployment names or concurrent changes stop the restore and leave things as they were.
- Restoring never rewrites a Mod's original INI. In the main window it sends no keys to the game; the overlay's **Presets** page can apply a preset too, see [Shortcut panel and overlay](./Shortcut-Panel.md).

**In an EFF repository** the values come from the `state.ini` EFF keeps for each Mod, so F10 is not needed before saving, and the option is called **Include Mod parameters when saving/updating**. Restart the game after restoring. EFF and EFMI repositories have presets of their own.

## Outfits of one character

A combination preset covers the whole repository. An **outfit** covers one character: the clothes with the weapon and effects that go with them, changed together without touching anyone else.

- **Saving:** select the character in the workspace and choose **Outfits** beside the Mod list's heading, then **Save what is enabled as an outfit…**. The character's enabled Mods are checked; choose the weapons and effects from other folders yourself (those an earlier outfit used are checked already). Their values can be saved too. One character cannot have two outfits of the same name; two characters can.
- **Applying:** the same menu applies an outfit, with its values when it has some, or **Only the Mods**. The preview, conflict warnings, backup and rollback are those of combination presets, showing only this character's changes. Close the game and loader before values are written.
- **What is disabled:** Mods in the character's folder that the outfit does not have, and weapons and effects its other outfits use. Every other enabled Mod and value stays.
- **Shared Mods:** a weapon or effect that another character's outfit uses too is named and stays enabled.
- **Missing Mods**, deleted or with a renamed folder, are named, and the outfit cannot be applied until you save it again with **Update or rename…**. Renaming a character in the app updates its outfits.
- **Pictures and stars:** each outfit's menu has **Star** and **Set preview**, from what the game shows now or a local file. The app keeps only its own reduced copy: changing or clearing it touches neither the original file, the outfit nor any other outfit, also one of the same name. Starred outfits come first, and **Only starred outfits** at the end of the menu hides the others.
- **To another computer:** each outfit's menu has **Export to a file…**, and the menu ends with **Import an outfit from a file…**. The file (`.imm-outfit.json`) holds the Mods' relative paths and values, not the Mods, the picture, the star or where your folders are. On import you choose the character, so its folder may have another name there; missing Mods are listed and stay in the outfit, which can be applied once they are in the repository. A taken name gets a number and nothing is replaced, and importing enables no Mod. A file from a newer version, or with a path outside the repository, is refused.
- The overlay's **Mods** page saves and applies outfits as well, changing only the Mods; see [Shortcut Panel](Shortcut-Panel.md).

## Sharing a preset without Mod files

**Share preset** writes the selected preset to a small `.imm-share.json` file: the Mods it uses (by their path in the repository, such as `Character/Mod`) and, if the preset saved them, their values. It contains no Mod files.

- **Import shared preset** first shows how many of those Mods this repository has, which ones are missing, and a warning when the preset came from another game. Missing Mods are listed, never downloaded.
- Importing creates a new combination preset with the Mods you have, plus a state slot with the same name for each of those Mods that has values. An existing slot with that name is never replaced. Nothing is deployed until you restore the preset.
- Every path, variable and value is checked as untrusted input. Files above 4 MB are refused, and a preset that would be larger is not exported.

To give someone the Mod files as well, export a bundle instead.

## Bundles

**Export Bundle** and **Install Bundle** in Presets move combinations between repositories:

- **Export** packs the selected preset's **saved** values and all its Mod files. Update the profile first to include the latest state.
- **Install** previews first, listing new Mods, identical Mods that can be reused, and conflicts. Existing Mods with different contents are never overwritten or renamed.
- After confirmation the bundle is saved as a new preset and, by default, the restore preview opens; uncheck it to install and save only. Close the game and loader before restoring.
- Only combination ZIPs made by this app are accepted, not ordinary Mod archives. Bundles are not encrypted; check private files and the authors' permissions before sharing.

Format and testing details: [Combination bundles](../../development/Combination-Bundles.md).

## Values and backups

- Only recognized numeric `global persist` values are supported, and they must already be in `d3dx_user.ini` when saved; Mod defaults never stand in for missing values.
- Only recognized deployments in this repository are managed. Copy mode matches a unique folder name and can't tell a hand-made copy with the same name apart, so review removals; directory links are checked against their real targets.
- Presets are stored in `WinUI3/beta-shell.json` under `ConfigurationProfiles`. Renaming folders, changing namespaces or updating Mods may require saving again.
- Value writes create `d3dx_user.ini.imm-persist-*.bak` beside the file; deployment backups are in the **Install Backups** card on the Updates page. Undoing a deployment does not undo values; don't overwrite newer changes with an old whole-file backup.
- A file check is not an in-game check. This feature doesn't guarantee compatibility with every Mod, loader or game, or account safety.

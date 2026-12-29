# Integrated Endfield Launch

> For 4.3 and later; Vulkan, DX11 and EFF from 5.1. [中文](../zh-CN/终末地启动.md) · [User guide](./User-Guide.md)

> [!WARNING]
> **Your account may be banned.** The integrated launch changes the normal launch chain, and EFMI and EFF both make the game load third-party files, and EFF's author warns of bans too. Nothing in this app, no check and no successful start makes them safe. Try them with a spare account first, and do not use them with an account you cannot afford to lose. See [Risks](#risks).

Endfield repositories can use the **integrated Endfield launch**. The manager creates the game directly under the officially signed `Games.exe`, and hands off to XXMI / EFMI when Mods are wanted. The component is built in, so EndfieldBridge no longer needs a separate download.

Open it from Dashboard → Current Repository Paths → **Launch method**. The choice is saved per repository and does not affect other games. Opening the settings never starts the game.

## Setup

1. Choose the **game executable**: `Endfield.exe` in the game folder, next to `Endfield_Data`.
2. The **official launcher** may stay empty. The manager then finds the official `Games.exe` and verifies its signature, and remembers the last verified file to try first next time.
3. For Mods, select the actual **XXMI launcher** and turn on *Load Mods through XXMI / EFMI*.
4. Use **Check** to verify the game path and the official signature. With Mods on, it also checks that the EFMI setup is complete.
5. Before the first Mod launch, exit the game and XXMI, then use **Back up and set up EFMI**. The XXMI configuration is backed up, only seven EFMI launch fields change, and the first restore point is kept.
6. Enable integrated launch and confirm the risk before setting up EFMI, then save. Setup immediately writes both the XXMI configuration and the profile its callback needs; cancelling or closing the settings does not undo completed setup. **Run Launcher** then shows one UAC prompt and launches in the background, without a bridge window.

After setup, XXMI callbacks can read the saved paths and arguments without a prior launch from the manager. Run XXMI as administrator when using it independently, and save after editing settings. An active launch session blocks replacement of its callback profile.

On the first XXMI launch, XXMI reports an unverified custom command. Check that it points to this manager's `ModFolderCopier.WinUI.exe --endfield-game-only --from-xxmi`, then choose **Keep**. Choosing *Reset* clears the command.

## Vulkan or DX11

With the integrated launch on, the launch settings also choose how the game draws. Otherwise your launcher decides.

| | Vulkan | DX11 |
| --- | --- | --- |
| EFF Mods | work | work |
| EFMI Mods | do not load | work |
| DLSS Frame Generation | yes, with an RTX 40 or newer | no |
| In short | the game's own default, with newer display technology; on a card that supports it usually without noticeable stutter | more compatible; use it when Vulkan crashes or stutters on your card |

The first start with Vulkan is slower while shaders are compiled. EFF chooses neither mode: it follows the game.

## Starting with EFF

EFF loads with the game, so an EFF repository does not use XXMI, which would bring EFMI in as well. Do steps 1, 2 and 4 of the setup, then turn on the integrated launch, confirm the risk and save; the EFMI steps are not needed. Without the integrated launch, choose the official launcher under the repository's paths on the Dashboard. After a game update, reinstall EFF if the repository says that a file is missing: an update can replace it.

## Switching back

Choosing *Existing loader* only changes the manager's entry. If EFMI was set up, use **Restore EFMI** first, which returns the seven fields to their values before setup. Restore before moving the manager folder too, because XXMI's command contains the manager's absolute path.

Restore checks the fields installed during setup. Later changes to the game folder, launch mode or process settings stop restoration and leave the current configuration intact. XXMI's later command authorization signature and unrelated settings do not block restoration. For an older restore point without an installed-field record, run **Back up and set up EFMI** again before restoring; the original pre-bridge fields are retained. Restore the current XXMI installation before adapting a different one, so its restore point cannot be lost. If that installation has been removed, its restore point can no longer be used; setting up the new installation retires it automatically (the file stays in `backups/endfield-launch` and is not deleted). The game folder is compared as a path, so XXMI rewriting its case or separators does not block restoration. Next to the XXMI configuration, the first `.imm-endfield-*.bak` backup and the five newest are kept.

## Migrating from the standalone EndfieldBridge

Opening the settings or running the launcher imports settings from `cache/optional-tools/EndfieldBridge-0.3.2-win-x64` and adopts the old bridge's EFMI restore point. If EFMI was set up with the old bridge, use **Back up and set up EFMI** once to point the command at the manager; the original restore point is kept. Then choose *Keep* in XXMI once more. Afterwards you may delete the old bridge folder yourself.

## Checking Mod compatibility

This is the check of an EFMI repository; an EFF repository has **Check EFF Mods** instead, see the [user guide](./User-Guide.md#49-endfield-eff-repositories-and-mod-conversion). From 5.1 both are also in the **EFMI** or **EFF** menu at the top of the Repositories page.

After a game or loader update, an Endfield repository offers **Check Endfield Mod compatibility** beside the view buttons on the Repositories page (Ctrl+K finds it too). It reads every Mod's INI files in the repository and the EFMI that holds the loader Mods folder, and lists:

- **Needs a newer EFMI**: the Mod's `required_version` is above the installed EFMI, which refuses to load it.
- **Needs a newer XXMI DLL**: the Mod matches textures by dHash (`match_dhash`), which needs XXMI DLL 1.3.2 or later.
- **Old matching format**: a section with `match_first_index` but no `match_index_count`, which XXMI DLL 0.8.5 and later no longer match.
- **RabbitFX missing**: the Mod uses RabbitFX, but none is enabled in the loader Mods folder.
- **Intel GPU**: on a PC with an Intel GPU, Mods whose merged skeleton is still declared as `RWBuffer` may not show on that GPU.

The check only reads files: it changes no Mod or setting and repairs nothing. It looks only at what the INI files declare, so "nothing found" does not prove a Mod looks right in the game, and a Mod that does not use the EFMI interface is listed as "could not be judged". The loader Mods folder must be the `Mods` folder inside EFMI (with `Core\EFMI\main.ini` one level up); otherwise the EFMI version is not checked.

## Risks

The integrated launch changes the normal launch chain. Loading Mods through XXMI / EFMI or EFF involves third-party DLLs in the game and may lead to account penalties or bans; EFF's author warns of this too. Signature checks, successful launches and passing tests do not establish official approval or account safety. If you cannot accept the risk, use the official launcher without third-party Mods.

Launching requires administrator rights. Settings, logs, restore points and launch status are stored under the manager's `backups/endfield-launch` folder and may contain local paths. The manager does not read account passwords, upload logs, or read XXMI private keys.

## License

The launch component derives from EndfieldBridge 0.3.2 and is licensed AGPL-3.0-only. Its launch core was adapted from endfield-nolauncher / Better-Endfield. Manager builds that include it are distributed as a whole under AGPL-3.0-only; other repository files remain MIT. See [LICENSING.md](../../LICENSING.md) and the [component NOTICE](../../../src/IntegratedModManager.EndfieldLaunch/NOTICE.md).

## Manager 4.1.1–4.2.0 (standalone bridge)

These versions offered a separately downloaded EndfieldBridge 0.3.2 (pinned, SHA-256 verified) installed under `cache/optional-tools`, with its own configuration window and `--launch` entry. Its release, risk statement and source remain at [uyujkk/EndfieldBridge](https://github.com/uyujkk/EndfieldBridge/releases/tag/v0.3.2).

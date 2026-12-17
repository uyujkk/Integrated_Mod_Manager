// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 EndfieldBridge contributors and Integrated Mod Manager contributors.
// Modified 2026-10-21: configuration operations formerly behind the bridge window, exposed
// to the manager's settings page; see NOTICE.md.
using System.Text.Json;

namespace IntegratedModManager.EndfieldLaunch;

/// <summary>The operations the manager's settings page offers. None of them starts the game.</summary>
public sealed class EndfieldLaunchService
{
    public EndfieldLaunchService(string dataDirectory, string launchExecutable, Func<string, bool>? isProcessRunning = null)
    {
        Store = new LaunchStore(dataDirectory);
        Integration = new XxmiIntegration(launchExecutable, Store, isProcessRunning);
    }

    public LaunchStore Store { get; }

    public XxmiIntegration Integration { get; }

    /// <summary>Saves settings for XXMI callbacks even before the first manager launch.</summary>
    public void SaveSettings(LaunchProfile profile)
    {
        if (LaunchCommand.IsLaunchRunning())
        {
            throw new EndfieldLaunchException("启动会话正在运行，请结束后再保存设置。", "A launch session is running. Wait for it to end before saving settings.");
        }

        EndfieldGame.ValidateProfile(profile);
        if (!EndfieldGame.IsValidGame(profile.Game))
        {
            throw new EndfieldLaunchException("游戏路径必须包含 Endfield.exe 和同目录 Endfield_Data。", "The game path must contain Endfield.exe alongside Endfield_Data.");
        }

        LaunchProfile saved = profile.Clone();
        saved.SessionId = string.Empty;
        Store.SaveProfile(saved);
    }

    /// <summary>Adapts EFMI and persists the callback profile. Returns null if already configured.</summary>
    public string? ConfigureXxmi(LaunchProfile profile)
    {
        Integration.EnsureClosed();
        if (LaunchCommand.IsLaunchRunning())
        {
            throw new EndfieldLaunchException("启动会话正在运行，请结束后再适配。", "A launch session is running. Wait for it to end before setup.");
        }

        bool configured = Integration.IsConfigured(profile);
        if (configured) Integration.ValidateMode(profile);
        string configPath = XxmiIntegration.ConfigPath(profile.Xxmi);
        string? configBefore = ReadIfExists(configPath);
        string? stateBefore = ReadIfExists(Store.RestoreStatePath);
        // The two writes of the setup and the settings save are one step: what the setup wrote is known from the
        // setup itself, not read back, and a failure at any point after the first write undoes it (external review P2-35).
        var writes = new XxmiSetupWrites();
        string backup;
        try
        {
            backup = Integration.Apply(profile, allowConfigured: true, writes: writes);
        }
        catch (Exception ex) when (writes.State is not null && ex is IOException or UnauthorizedAccessException)
        {
            throw UndoSetupAfterFailedSave(configPath, configBefore, writes.Config, stateBefore, writes.State, writes.Backup, ex, setupWritten: false);
        }
        LaunchProfile saved = profile.Clone();
        saved.WithMods = true;
        try
        {
            SaveSettings(saved);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndfieldLaunchException or JsonException)
        {
            // XXMI already starts the manager, but the manager has nothing to start the game with (review finding 18).
            throw UndoSetupAfterFailedSave(configPath, configBefore, writes.Config, stateBefore, writes.State, writes.Backup, ex);
        }
        return configured ? null : backup;
    }

    /// <summary>
    /// Puts XXMI's configuration and the restore point back as they were before this setup, each only while it still
    /// holds what this setup wrote. When that is not possible the setup stays, and the message says so.
    /// </summary>
    /// <param name="configWritten">What the setup wrote to XXMI's configuration; null when that write did not begin.</param>
    /// <param name="backup">The full-file backup of XXMI's configuration, named when the undo cannot finish.</param>
    private EndfieldLaunchException UndoSetupAfterFailedSave(string configPath, string? configBefore, string? configWritten,
        string? stateBefore, string? stateWritten, string? backup, Exception cause, bool setupWritten = true)
    {
        string reason = cause is EndfieldLaunchException launch ? launch.Text.En : cause.Message;
        string reasonZh = cause is EndfieldLaunchException launchZh ? launchZh.Text.Zh : cause.Message;
        try
        {
            // Each file goes back only while it holds what the setup wrote, or is already as it was.
            string? configNow = ReadIfExists(configPath), stateNow = ReadIfExists(Store.RestoreStatePath);
            bool configAsBefore = configNow == configBefore, stateAsBefore = stateNow == stateBefore;
            if (configBefore is null || stateWritten is null
                || !configAsBefore && (configWritten is null || configNow != configWritten)
                || !stateAsBefore && stateNow != stateWritten)
            {
                throw new IOException("The XXMI configuration or the restore point changed after the setup.");
            }

            if (!configAsBefore) LaunchStore.WriteAtomic(configPath, configBefore);
            if (!stateAsBefore)
            {
                if (stateBefore is null) File.Delete(Store.RestoreStatePath);
                else LaunchStore.WriteAtomic(Store.RestoreStatePath, stateBefore);
            }
            return setupWritten
                ? new EndfieldLaunchException(
                    $"无法保存管理器的启动设置，EFMI 适配已撤销，XXMI 配置恢复为适配前的内容：{reasonZh}",
                    $"The manager's launch settings could not be saved, so the EFMI setup was undone and XXMI's configuration is as it was before: {reason}")
                : new EndfieldLaunchException(
                    $"无法写入 XXMI 配置，EFMI 适配已撤销，XXMI 配置和恢复点保持适配前的内容：{reasonZh}",
                    $"XXMI's configuration could not be written, so the EFMI setup was undone and XXMI's configuration and the restore point are as they were before: {reason}");
        }
        catch (Exception undo) when (undo is IOException or UnauthorizedAccessException)
        {
            string backupZh = backup is null ? string.Empty : $"适配前的 XXMI 配置备份在：{backup}\n";
            string backupEn = backup is null ? string.Empty : $"XXMI's configuration from before the setup is backed up at: {backup}\n";
            return new EndfieldLaunchException(
                $"EFMI 只适配了一半：XXMI 已改为通过管理器启动，但管理器的启动设置没有保存（{reasonZh}），撤销也没有完成（{undo.Message}）。"
                    + "在这种状态下用 XXMI 启动会失败。请关闭占用设置文件的程序后再点一次“备份并适配 EFMI”，或点“恢复 EFMI”回到适配前。\n" + backupZh,
                $"EFMI is only partly set up: XXMI now starts through the manager, but the manager's launch settings were not saved ({reason}) and undoing the setup did not finish ({undo.Message}). "
                    + "Starting from XXMI fails in this state. Close what holds the settings file and use Back up and set up EFMI again, or use Restore EFMI to go back.\n" + backupEn);
        }
    }

    private static string? ReadIfExists(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

    /// <summary>Checks the game path, the official launcher signature and, with Mods, the EFMI setup.</summary>
    public LaunchText Check(LaunchProfile profile)
    {
        EndfieldGame.ValidateProfile(profile);
        if (!EndfieldGame.IsValidGame(profile.Game))
        {
            throw new EndfieldLaunchException("游戏路径必须包含 Endfield.exe 和同目录 Endfield_Data。", "The game path must contain Endfield.exe alongside Endfield_Data.");
        }

        LaunchText report = new("游戏程序有效。\n", "Game executable is valid.\n");
        var failures = new List<LaunchText>();
        string? verified = null;
        foreach (string candidate in EndfieldGame.ParentCandidates(profile, Store.ReadCachedParent(profile.Game)))
        {
            try
            {
                string signer = OfficialLauncher.Verify(candidate);
                verified = candidate;
                report += new LaunchText($"官方启动器签名通过（{signer}）：{candidate}\n", $"Official launcher signature verified ({signer}): {candidate}\n");
                break;
            }
            catch (OfficialSignatureException ex)
            {
                failures.Add(ex.Text);
            }
        }

        if (verified is null)
        {
            LaunchText message = new("未找到签名有效的官方 Games.exe。", "No official Games.exe with a valid signature was found. ");
            foreach (LaunchText failure in failures) message += new LaunchText("\n", "\n") + failure;
            throw new EndfieldLaunchException(message);
        }

        if (string.IsNullOrWhiteSpace(profile.Parent)) Store.WriteCachedParent(profile.Game, verified);
        if (!profile.WithMods) return report + new LaunchText("未启用 Mod：将直接以官方父进程启动游戏。", "Mods disabled: the game starts directly under the official parent.");

        Integration.ValidateMode(profile);
        return report + new LaunchText("EFMI 适配完整。\n", "EFMI setup is complete.\n") + Integration.AuthorizationStatus(profile);
    }

    /// <summary>
    /// Settings saved by a standalone EndfieldBridge 0.3.x installed under
    /// <paramref name="legacyInstallDirectory"/>, or <see langword="null"/> when none exist.
    /// </summary>
    public static LaunchProfile? ReadLegacyProfile(string legacyInstallDirectory)
    {
        foreach (string path in LegacyFiles(legacyInstallDirectory, "profile.json"))
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
                JsonElement root = document.RootElement;
                string Read(string name) => root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString() ?? string.Empty
                    : string.Empty;
                return new LaunchProfile
                {
                    Game = Read("Game"),
                    Parent = Read("Parent"),
                    Xxmi = Read("Xxmi"),
                    GameArguments = root.TryGetProperty("GameArguments", out JsonElement arguments) && arguments.ValueKind == JsonValueKind.String
                        ? arguments.GetString() ?? string.Empty
                        : "-force-d3d11",
                    WithMods = root.TryGetProperty("WithMods", out JsonElement mods) && mods.ValueKind == JsonValueKind.True
                };
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // An unreadable or damaged bridge file has nothing to import; the manager's own settings stay as they are.
            }
        }

        return null;
    }

    /// <summary>Adopts a standalone bridge's EFMI restore point so its original fields stay restorable.</summary>
    public bool AdoptLegacyRestoreState(string legacyInstallDirectory) =>
        LegacyFiles(legacyInstallDirectory, "integration-backup.json").Any(Integration.AdoptLegacyRestoreState);

    private static IEnumerable<string> LegacyFiles(string legacyInstallDirectory, string name)
    {
        // 0.3.2 keeps state in data\; 0.3.0/0.3.1 kept it beside the executable.
        foreach (string path in new[] { Path.Combine(legacyInstallDirectory, "data", name), Path.Combine(legacyInstallDirectory, name) })
        {
            if (File.Exists(path)) yield return path;
        }
    }
}

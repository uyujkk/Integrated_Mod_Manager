using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Integrated Mod Manager")]
[assembly: AssemblyProduct("Integrated Mod Manager")]
[assembly: AssemblyCopyright("Copyright (c) 2026 uyujkk")]
[assembly: AssemblyVersion("4.9.0.0")]
[assembly: AssemblyFileVersion("4.9.0.0")]
[assembly: AssemblyInformationalVersion("4.9.0")]

internal static class WinUILauncher
{
    [STAThread]
    private static void Main(string[] args)
    {
        // "--update-trial <token>": started by an update to see its new version run (PR #204 re-review).
        string trialToken = null;
        for (int index = 0; index + 1 < args.Length; index++)
        {
            if (string.Equals(args[index], "--update-trial", StringComparison.OrdinalIgnoreCase))
            {
                trialToken = args[index + 1].Trim();
            }
        }

        string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
        string runtimeDirectory = Path.Combine(baseDirectory, "WinUI3");
        string targetExe = Path.Combine(runtimeDirectory, "ModFolderCopier.WinUI.exe");
        bool chinese = UsesChinese(runtimeDirectory);
        string failedTitle = chinese ? "启动失败" : "Could Not Start";

        // An update cut off before it finished (pre-release review): it is put back before the app starts, so a mix
        // of old and new files never runs. When that does not work, the app does not start.
        if (!RecoverInterruptedUpdate(baseDirectory, chinese, failedTitle, trialToken))
        {
            return;
        }

        if (!File.Exists(targetExe))
        {
            MessageBox.Show(
                (chinese ? "未找到 WinUI 3 运行文件：\n" : "The WinUI 3 program file was not found:\n") + targetExe,
                failedTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = targetExe,
                WorkingDirectory = runtimeDirectory,
                UseShellExecute = false
            };
            // The app reports with this token once its window is up; only that report confirms the update.
            if (acceptedTrialToken != null)
            {
                startInfo.EnvironmentVariables["IMM_UPDATE_TRIAL"] = acceptedTrialToken;
            }

            Process process = Process.Start(startInfo);
            if (process == null)
            {
                throw new InvalidOperationException(chinese ? "WinUI 3 程序没有成功启动。" : "The WinUI 3 program did not start.");
            }
        }
        catch (Win32Exception ex)
        {
            if (ex.NativeErrorCode == 1223)
            {
                MessageBox.Show(
                    (chinese
                        ? "启动 WinUI 3 版本时被 Windows 取消。\n\n" +
                          "请尝试：\n" +
                          "1. 先把压缩包完整解压到普通文件夹\n" +
                          "2. 右键压缩包或 EXE，检查属性里是否有“解除锁定”\n" +
                          "3. 确认安全软件或系统弹窗没有拦截程序\n\n" +
                          "详细信息："
                        : "Windows canceled starting the WinUI 3 version.\n\n" +
                          "Try this:\n" +
                          "1. Extract the whole archive to a normal folder first\n" +
                          "2. Right-click the archive or EXE and check Properties for \"Unblock\"\n" +
                          "3. Make sure security software or a system prompt did not block the program\n\n" +
                          "Details: ") + ex.Message,
                    failedTitle,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(
                (chinese ? "启动 WinUI 3 版本失败：\n" : "Could not start the WinUI 3 version:\n") + ex.Message,
                failedTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                (chinese ? "启动 WinUI 3 版本失败：\n" : "Could not start the WinUI 3 version:\n") + ex.Message,
                failedTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    // The marker LocalUpdateAgent writes into the install folder before it changes anything, and removes once every
    // file of the new version is in place (or all were put back). Its first line is the update's backup folder, which
    // holds the journal and a copy of the agent that wrote it; that agent puts the install back. Compiled by the .NET
    // Framework compiler (C# 5): no newer syntax here.
    private const string PendingUpdateMarkerName = ".update-in-progress";

    // The same name LocalUpdateAgent.UpdateLockName builds, with the same code (a test compares the two): the update
    // holds this lock while it changes the install folder, and the recovery while it puts it back.
    internal static string UpdateLockName(string installRoot)
    {
        string key = Path.GetFullPath(installRoot).TrimEnd('\\', '/').ToUpperInvariant();
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
            return "Local\\IntegratedModManager.Update." + BitConverter.ToString(hash).Replace("-", string.Empty);
        }
    }

    // True when the update that wrote the marker still holds the lock, so it is running now and not cut off. A lock
    // left by a process that ended counts as free. The lock is let go again at once: the recovery takes it itself.
    private static bool UpdateStillRunning(string installRoot)
    {
        using (var mutex = new Mutex(false, UpdateLockName(installRoot)))
        {
            bool taken;
            try
            {
                taken = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                taken = true;
            }

            if (taken)
            {
                mutex.ReleaseMutex();
            }

            return !taken;
        }
    }

    // Set when this launcher was started by the update that holds the lock, for its trial start.
    private static string acceptedTrialToken;

    // True when the marker says every new file is in place ("phase=starting") and names this trial's token: the update
    // that holds the lock started this launcher itself. Any other start while it holds the lock waits.
    private static bool MarkerStartsTrial(string marker, string trialToken)
    {
        if (string.IsNullOrEmpty(trialToken))
        {
            return false;
        }

        try
        {
            if (!File.Exists(marker))
            {
                return false;
            }

            bool starting = false;
            bool ours = false;
            foreach (string line in File.ReadAllLines(marker))
            {
                string trimmed = line.Trim();
                starting |= string.Equals(trimmed, "phase=starting", StringComparison.Ordinal);
                ours |= string.Equals(trimmed, "token=" + trialToken, StringComparison.Ordinal);
            }

            return starting && ours;
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return false;
    }

    private static bool RecoverInterruptedUpdate(string installRoot, bool chinese, string failedTitle, string trialToken)
    {
        string marker = Path.Combine(installRoot, PendingUpdateMarkerName);

        // Started while an update is at work (pre-release review): neither put its files back under it nor start the
        // app, whether it is still preparing (no marker yet) or changing files. The lock is checked first, marker or
        // not (PR #204 re-review). Once every new file is in place the update writes "phase=starting" with a token and
        // starts this launcher with that token to see the new version run: only then does the app start. With the
        // lock free, a marker in any phase means the update was cut off, and the install is put back.
        if (UpdateStillRunning(installRoot))
        {
            if (MarkerStartsTrial(marker, trialToken))
            {
                acceptedTrialToken = trialToken;
                return true;
            }

            MessageBox.Show(
                chinese
                    ? "更新仍在进行。请等它完成、应用自动重新打开后再使用；如果几分钟后仍未打开，请再次启动。"
                    : "An update is still running. Wait until it finishes and the app opens again; if it has not opened after a few minutes, start it again.",
                chinese ? "正在更新" : "Update Running",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return false;
        }

        if (!File.Exists(marker))
        {
            // No update is at work and none was cut off.
            return true;
        }

        string backupRoot = string.Empty;
        try
        {
            foreach (string line in File.ReadAllLines(marker))
            {
                if (line.Trim().Length > 0)
                {
                    backupRoot = line.Trim();
                    break;
                }
            }

            string agent = backupRoot.Length == 0 ? string.Empty : Path.Combine(backupRoot, "LocalUpdateAgent.exe");
            if (agent.Length > 0 && File.Exists(agent))
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = agent,
                    Arguments = "--recover-install-root \"" + installRoot.TrimEnd('\\') + "\" --language " + (chinese ? "zh" : "en"),
                    WorkingDirectory = installRoot,
                    UseShellExecute = false
                };
                using (Process process = Process.Start(startInfo))
                {
                    if (process != null)
                    {
                        process.WaitForExit();
                        // The agent shows its own message when it could not put everything back.
                        return process.ExitCode == 0 && !File.Exists(marker);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                (chinese ? "上次更新在完成前被中断，无法自动还原：\n" : "The last update was cut off and could not be put back automatically:\n") + ex.Message
                + (chinese ? "\n\n安装文件夹可能混有新旧文件。请重新安装，或用备份还原：\n" : "\n\nThe install folder may mix old and new files. Reinstall, or restore from the backup:\n") + backupRoot,
                failedTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return false;
        }

        MessageBox.Show(
            (chinese
                ? "上次更新在完成前被中断，找不到用来还原的更新程序。安装文件夹可能混有新旧文件。请重新安装，或用备份还原：\n"
                : "The last update was cut off, and the updater that would put it back was not found. The install folder may mix old and new files. Reinstall, or restore from the backup:\n")
            + (backupRoot.Length == 0 ? marker : backupRoot),
            failedTitle,
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
        return false;
    }

    // The app's saved language (config.ini, base64 "language=" field): Chinese only for "zh".
    // Before the first start there is no config, so the system language decides.
    private static bool UsesChinese(string runtimeDirectory)
    {
        try
        {
            string config = Path.Combine(runtimeDirectory, "config.ini");
            if (File.Exists(config))
            {
                foreach (string line in File.ReadAllLines(config))
                {
                    if (!line.StartsWith("language=", StringComparison.Ordinal)) continue;
                    string value = Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring("language=".Length).Trim()));
                    return string.Equals(value, "zh", StringComparison.OrdinalIgnoreCase);
                }
            }
        }
        catch (Exception)
        {
            // An unreadable config falls back to the system language.
        }

        return CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
    }
}

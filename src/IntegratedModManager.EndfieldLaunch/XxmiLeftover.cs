// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Integrated Mod Manager contributors.
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace IntegratedModManager.EndfieldLaunch;

/// <summary>
/// An XXMI that runs without a window: its process can outlive the window (seen after an update error in XXMI 2.5.0),
/// and a new start would be handed to it and do nothing. The user cannot close what they cannot see, so the manager
/// offers to end it. Known by its id and its start time, as Windows gives an id to another program later.
/// </summary>
public sealed record XxmiLeftover(int ProcessId, DateTime StartedAtUtc)
{
    public const string ProcessName = "XXMI Launcher";

    /// <summary>An XXMI that is only starting has no window yet either; after this long it counts as left over.</summary>
    public static readonly TimeSpan StartsWithin = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The running XXMI processes when they are all left over. Empty when none runs, one shows a window, or one has only
    /// just started. Needs no administrator rights, also for an XXMI that has them.
    /// </summary>
    public static IReadOnlyList<XxmiLeftover> FindAll()
    {
        var seen = new List<(XxmiLeftover Process, bool HasWindow)>();
        foreach (Process process in Process.GetProcessesByName(ProcessName))
        {
            using (process)
            {
                try
                {
                    seen.Add((new XxmiLeftover(process.Id, process.StartTime.ToUniversalTime()), HasVisibleWindow(process.Id)));
                }
                catch (InvalidOperationException)
                {
                    // Ended since the list was made.
                }
                catch (Win32Exception)
                {
                    // Nothing is known about it, so it is not called a leftover.
                    return [];
                }
            }
        }

        return Choose(seen, DateTime.UtcNow);
    }

    internal static IReadOnlyList<XxmiLeftover> Choose(IReadOnlyCollection<(XxmiLeftover Process, bool HasWindow)> seen, DateTime nowUtc) =>
        seen.All(item => !item.HasWindow && nowUtc - item.Process.StartedAtUtc >= StartsWithin) ? [.. seen.Select(item => item.Process)] : [];

    /// <summary>Whether this very process still runs.</summary>
    public bool IsRunning()
    {
        using Process? process = Open();
        return process is not null;
    }

    /// <summary>
    /// Ends this very process unless a window of it came up meanwhile. Returns whether it is gone; false also when it
    /// runs as administrator and this process does not.
    /// </summary>
    public bool End()
    {
        try
        {
            using Process? process = Open();
            if (process is null) return true;
            if (HasVisibleWindow(ProcessId)) return false;
            process.Kill();
            return process.WaitForExit(5000);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return !IsRunning();
        }
    }

    /// <summary>For the command line of the elevated process that ends it (<see cref="LaunchCommand.EndXxmiVerb"/>).</summary>
    internal string Argument => string.Create(CultureInfo.InvariantCulture, $"{ProcessId}:{StartedAtUtc.Ticks}");

    internal static XxmiLeftover? Parse(string argument)
    {
        string[] parts = argument.Split(':');
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int id)
            && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks)
            && ticks <= DateTime.MaxValue.Ticks
            ? new XxmiLeftover(id, new DateTime(ticks, DateTimeKind.Utc))
            : null;
    }

    private Process? Open()
    {
        Process? process = null;
        try
        {
            process = Process.GetProcessById(ProcessId);
            if (string.Equals(process.ProcessName, ProcessName, StringComparison.OrdinalIgnoreCase)
                && (process.StartTime.ToUniversalTime() - StartedAtUtc).Duration() < TimeSpan.FromSeconds(1)) return process;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // Gone, or another program has the id.
        }

        process?.Dispose();
        return null;
    }

    // Any window the user can see, a dialog of a hidden main window too, which Process.MainWindowHandle leaves out.
    private static bool HasVisibleWindow(int processId)
    {
        bool found = false;
        EnumWindows((window, unused) =>
        {
            GetWindowThreadProcessId(window, out uint owner);
            if (owner != processId || !IsWindowVisible(window) || !GetWindowRect(window, out Rect bounds)
                || bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top) return true;
            found = true;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out Rect bounds);
}

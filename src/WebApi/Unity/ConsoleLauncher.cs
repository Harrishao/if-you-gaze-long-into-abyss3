using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx;
using IfYouGazeLongIntoAbyss3.WebApi.Core;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.WebApi.Unity;

public static class ConsoleLauncher
{
    private const string GlassLayerClassName = "IYGLIA3GlassLayer";
    private const int SwShow = 5;
    private const int SwMinimize = 6;
    private const int SwRestore = 9;
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const uint GwOwner = 4;

    private static bool _wasToggleKeyDown;
    private static int _lastToggleVirtualKey;
    private static readonly uint CurrentProcessId = (uint)Environment.ProcessId;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    public static void TryAutoLaunch()
    {
        try
        {
            bool enabled = PluginConfig.AutoLaunchConsole.Value;
            string pluginDir = ResolvePluginDirectory();
            string? exePath = ConsoleLaunchResolver.ResolveExecutablePath(pluginDir, File.Exists);
            bool alreadyRunning = GetConsoleProcessIds().Count > 0;

            ConsoleLaunchDecision decision = ConsoleLaunchResolver.DecideLaunch(
                enabled,
                alreadyRunning,
                exePath);

            switch (decision)
            {
                case ConsoleLaunchDecision.Disabled:
                    return;

                case ConsoleLaunchDecision.AlreadyRunning:
                    Plugin.Log.LogInfo("[Console] Console executable is already running; skipping auto-launch.");
                    return;

                case ConsoleLaunchDecision.ExecutableNotFound:
                    Plugin.Log.LogWarning(
                        $"[Console] Auto-launch skipped: '{ConsoleLaunchResolver.ConsoleExecutableName}' not found under '{pluginDir}'.");
                    return;

                case ConsoleLaunchDecision.Launch:
                    LaunchExecutable(exePath!);
                    return;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Console] Auto-launch failed: {ex.Message}");
        }
    }

    public static void TickToggleHotkey()
    {
        try
        {
            KeyCode key = PluginConfig.ToggleConsoleKey.Value;
            if (key == KeyCode.None)
            {
                _wasToggleKeyDown = false;
                _lastToggleVirtualKey = 0;
                return;
            }

            if (ConsoleLaunchResolver.TryMapKeyCodeToVirtualKey(key.ToString(), out int vk))
            {
                if (vk != _lastToggleVirtualKey)
                {
                    _wasToggleKeyDown = false;
                    _lastToggleVirtualKey = vk;
                }

                bool isDown = (GetAsyncKeyState(vk) & 0x8000) != 0;
                bool justPressed = isDown && !_wasToggleKeyDown;
                _wasToggleKeyDown = isDown;

                if (!justPressed)
                {
                    return;
                }

                IntPtr fgHwnd = GetForegroundWindow();
                if (fgHwnd == IntPtr.Zero)
                {
                    return;
                }

                GetWindowThreadProcessId(fgHwnd, out uint fgPid);
                HashSet<uint> consolePids = GetConsoleProcessIds();
                if (fgPid != CurrentProcessId && !consolePids.Contains(fgPid))
                {
                    return;
                }

                ToggleConsoleCore(consolePids, fgHwnd, fgPid);
                return;
            }

            _wasToggleKeyDown = false;
            _lastToggleVirtualKey = 0;
            if (Input.GetKeyDown(key))
            {
                IntPtr fgHwnd = GetForegroundWindow();
                GetWindowThreadProcessId(fgHwnd, out uint fgPid);
                ToggleConsoleCore(GetConsoleProcessIds(), fgHwnd, fgPid);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Console] Toggle hotkey error: {ex.Message}");
        }
    }

    private static void ToggleConsoleCore(HashSet<uint> consolePids, IntPtr fgHwnd, uint fgPid)
    {
        bool isRunning = consolePids.Count > 0;
        IntPtr consoleHwnd = isRunning ? FindConsoleMainWindow(consolePids) : IntPtr.Zero;
        IntPtr gameHwnd = fgPid == CurrentProcessId && fgHwnd != IntPtr.Zero
            ? fgHwnd
            : GetGameMainWindow();

        bool hasWindow = consoleHwnd != IntPtr.Zero;
        bool isVisible = hasWindow && IsWindowVisible(consoleHwnd);
        bool isMinimized = hasWindow && IsIconic(consoleHwnd);
        bool isConsoleFg = hasWindow && (fgHwnd == consoleHwnd || consolePids.Contains(fgPid));
        bool isOverlapped = false;

        if (hasWindow && isVisible && !isMinimized && !isConsoleFg && gameHwnd != IntPtr.Zero)
        {
            if (GetWindowRect(consoleHwnd, out NativeRect consoleRect) &&
                GetWindowRect(gameHwnd, out NativeRect gameRect))
            {
                isOverlapped = ConsoleLaunchResolver.RectsOverlap(
                    consoleRect.Left, consoleRect.Top, consoleRect.Right, consoleRect.Bottom,
                    gameRect.Left, gameRect.Top, gameRect.Right, gameRect.Bottom);
            }
        }

        ConsoleToggleDecision decision = ConsoleLaunchResolver.DecideToggle(
            isRunning,
            hasWindow,
            isVisible,
            isMinimized,
            isConsoleFg,
            isOverlapped);

        switch (decision)
        {
            case ConsoleToggleDecision.Launch:
            {
                string pluginDir = ResolvePluginDirectory();
                string? exePath = ConsoleLaunchResolver.ResolveExecutablePath(pluginDir, File.Exists);
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    LaunchExecutable(exePath);
                }
                else
                {
                    Plugin.Log.LogWarning(
                        $"[Console] Toggle launch skipped: '{ConsoleLaunchResolver.ConsoleExecutableName}' not found under '{pluginDir}'.");
                }
                break;
            }

            case ConsoleToggleDecision.ShowAndFocus:
                if (isMinimized)
                {
                    ShowWindow(consoleHwnd, SwRestore);
                }
                else if (!isVisible)
                {
                    ShowWindow(consoleHwnd, SwShow);
                }

                BringWindowToTop(consoleHwnd);
                SetForegroundWindow(consoleHwnd);
                break;

            case ConsoleToggleDecision.MinimizeAndFocusGame:
                ShowWindow(consoleHwnd, SwMinimize);
                if (gameHwnd != IntPtr.Zero)
                {
                    SetForegroundWindow(gameHwnd);
                }
                break;

            case ConsoleToggleDecision.None:
                break;
        }
    }

    private static void LaunchExecutable(string exePath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
            UseShellExecute = true
        };
        using Process? proc = Process.Start(psi);
        Plugin.Log.LogInfo($"[Console] Auto-launched console: '{exePath}' (pid={proc?.Id}).");
    }

    private static IntPtr GetGameMainWindow()
    {
        using Process self = Process.GetCurrentProcess();
        return self.MainWindowHandle;
    }

    private static IntPtr FindConsoleMainWindow(HashSet<uint> consolePids)
    {
        IntPtr titleMatch = IntPtr.Zero;
        IntPtr fallback = IntPtr.Zero;
        var classBuf = new StringBuilder(64);
        var titleBuf = new StringBuilder(128);

        EnumWindows((hWnd, _) =>
        {
            GetWindowThreadProcessId(hWnd, out uint pid);
            if (!consolePids.Contains(pid))
            {
                return true;
            }

            if (GetWindow(hWnd, GwOwner) != IntPtr.Zero)
            {
                return true;
            }

            if ((GetWindowLongW(hWnd, GwlExStyle) & WsExToolWindow) != 0)
            {
                return true;
            }

            classBuf.Clear();
            GetClassNameW(hWnd, classBuf, classBuf.Capacity);
            if (string.Equals(classBuf.ToString(), GlassLayerClassName, StringComparison.Ordinal))
            {
                return true;
            }

            titleBuf.Clear();
            GetWindowTextW(hWnd, titleBuf, titleBuf.Capacity);
            string title = titleBuf.ToString();
            if (title.Contains(ConsoleLaunchResolver.ConsoleWindowTitleMarker, StringComparison.Ordinal))
            {
                titleMatch = hWnd;
                return false;
            }

            if (fallback == IntPtr.Zero)
            {
                fallback = hWnd;
            }

            return true;
        }, IntPtr.Zero);

        return titleMatch != IntPtr.Zero ? titleMatch : fallback;
    }

    private static string ResolvePluginDirectory()
    {
        string? location = typeof(Plugin).Assembly.Location;
        string? dir = !string.IsNullOrWhiteSpace(location) ? Path.GetDirectoryName(location) : null;
        return !string.IsNullOrWhiteSpace(dir)
            ? dir
            : Path.Combine(Paths.PluginPath, MyPluginInfo.PLUGIN_NAME);
    }

    private static HashSet<uint> GetConsoleProcessIds()
    {
        var pids = new HashSet<uint>();
        Process[] processes = Process.GetProcessesByName(ConsoleLaunchResolver.ConsoleProcessName);
        for (int i = 0; i < processes.Length; i++)
        {
            try
            {
                pids.Add((uint)processes[i].Id);
            }
            catch
            {
                // Ignore exited process race.
            }
            finally
            {
                processes[i].Dispose();
            }
        }
        return pids;
    }
}

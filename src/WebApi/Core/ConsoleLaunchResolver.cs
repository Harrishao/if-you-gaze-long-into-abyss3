using System;
using System.IO;

namespace IfYouGazeLongIntoAbyss3.WebApi.Core;

public enum ConsoleLaunchDecision
{
    Disabled,
    AlreadyRunning,
    ExecutableNotFound,
    Launch
}

public enum ConsoleToggleDecision
{
    None,
    Launch,
    ShowAndFocus,
    MinimizeAndFocusGame
}

public static class ConsoleLaunchResolver
{
    public const string ConsoleExecutableName = "iyglia3-console.exe";
    public const string ConsoleProcessName = "iyglia3-console";
    public const string ConsoleWindowTitleMarker = "当你凝视深渊时";

    public static string? ResolveExecutablePath(string? pluginDirectory, Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(pluginDirectory) || fileExists == null)
        {
            return null;
        }

        string candidate = Path.Combine(pluginDirectory, ConsoleExecutableName);
        return fileExists(candidate) ? candidate : null;
    }

    public static ConsoleLaunchDecision DecideLaunch(
        bool autoLaunchEnabled,
        bool isAlreadyRunning,
        string? resolvedExecutablePath)
    {
        if (!autoLaunchEnabled)
        {
            return ConsoleLaunchDecision.Disabled;
        }

        if (isAlreadyRunning)
        {
            return ConsoleLaunchDecision.AlreadyRunning;
        }

        if (string.IsNullOrWhiteSpace(resolvedExecutablePath))
        {
            return ConsoleLaunchDecision.ExecutableNotFound;
        }

        return ConsoleLaunchDecision.Launch;
    }

    public static ConsoleToggleDecision DecideToggle(
        bool isProcessRunning,
        bool hasConsoleWindow,
        bool isConsoleVisible,
        bool isConsoleMinimized,
        bool isConsoleForeground,
        bool isOverlappedByGame)
    {
        if (!isProcessRunning)
        {
            return ConsoleToggleDecision.Launch;
        }

        if (!hasConsoleWindow)
        {
            return ConsoleToggleDecision.None;
        }

        if (!isConsoleVisible || isConsoleMinimized)
        {
            return ConsoleToggleDecision.ShowAndFocus;
        }

        if (isConsoleForeground)
        {
            return ConsoleToggleDecision.MinimizeAndFocusGame;
        }

        return isOverlappedByGame
            ? ConsoleToggleDecision.ShowAndFocus
            : ConsoleToggleDecision.MinimizeAndFocusGame;
    }

    public static bool RectsOverlap(
        int leftA, int topA, int rightA, int bottomA,
        int leftB, int topB, int rightB, int bottomB) =>
        leftA < rightB && rightA > leftB && topA < bottomB && bottomA > topB;

    public static bool TryMapKeyCodeToVirtualKey(string? keyCodeName, out int virtualKey)
    {
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(keyCodeName))
        {
            return false;
        }

        string name = keyCodeName.Trim();
        if (string.Equals(name, "None", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(name, "BackQuote", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "Tilde", StringComparison.OrdinalIgnoreCase))
        {
            virtualKey = 0xC0; // VK_OEM_3 (` / ~)
            return true;
        }

        if (name.Length == 6 &&
            name.StartsWith("Alpha", StringComparison.OrdinalIgnoreCase) &&
            name[5] >= '0' && name[5] <= '9')
        {
            virtualKey = 0x30 + (name[5] - '0');
            return true;
        }

        if (name.Length == 1)
        {
            char c = char.ToUpperInvariant(name[0]);
            if (c >= 'A' && c <= 'Z')
            {
                virtualKey = c;
                return true;
            }
        }

        if (name.Length >= 2 && (name[0] == 'F' || name[0] == 'f') &&
            int.TryParse(name.Substring(1), out int fNum) && fNum >= 1 && fNum <= 12)
        {
            virtualKey = 0x70 + (fNum - 1);
            return true;
        }

        virtualKey = name.ToLowerInvariant() switch
        {
            "insert" => 0x2D,
            "delete" => 0x2E,
            "home" => 0x24,
            "end" => 0x23,
            "pageup" => 0x21,
            "pagedown" => 0x22,
            "pause" => 0x13,
            "tab" => 0x09,
            "space" => 0x20,
            "escape" => 0x1B,
            "minus" => 0xBD,
            "equals" => 0xBB,
            "leftbracket" => 0xDB,
            "rightbracket" => 0xDD,
            "backslash" => 0xDC,
            "semicolon" => 0xBA,
            "quote" => 0xDE,
            "comma" => 0xBC,
            "period" => 0xBE,
            "slash" => 0xBF,
            _ => 0
        };

        return virtualKey != 0;
    }
}

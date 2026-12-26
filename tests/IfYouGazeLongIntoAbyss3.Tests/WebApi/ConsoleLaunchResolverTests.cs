using System.IO;
using IfYouGazeLongIntoAbyss3.WebApi.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.WebApi;

public class ConsoleLaunchResolverTests
{
    [Fact]
    public void ResolveExecutablePath_ReturnsPathOnlyWhenFileExistsInPluginDir()
    {
        string expected = Path.Combine(@"C:\Games\Plugins\IYGLIA3", ConsoleLaunchResolver.ConsoleExecutableName);

        Assert.Equal(expected, ConsoleLaunchResolver.ResolveExecutablePath(
            @"C:\Games\Plugins\IYGLIA3",
            path => path == expected));

        Assert.Null(ConsoleLaunchResolver.ResolveExecutablePath(
            @"C:\Games\Plugins\IYGLIA3",
            _ => false));

        Assert.Null(ConsoleLaunchResolver.ResolveExecutablePath(null, _ => true));
        Assert.Null(ConsoleLaunchResolver.ResolveExecutablePath("   ", _ => true));
    }

    [Theory]
    [InlineData(false, false, @"C:\p\iyglia3-console.exe", ConsoleLaunchDecision.Disabled)]
    [InlineData(false, true, null, ConsoleLaunchDecision.Disabled)]
    [InlineData(true, true, @"C:\p\iyglia3-console.exe", ConsoleLaunchDecision.AlreadyRunning)]
    [InlineData(true, true, null, ConsoleLaunchDecision.AlreadyRunning)]
    [InlineData(true, false, null, ConsoleLaunchDecision.ExecutableNotFound)]
    [InlineData(true, false, "   ", ConsoleLaunchDecision.ExecutableNotFound)]
    [InlineData(true, false, @"C:\p\iyglia3-console.exe", ConsoleLaunchDecision.Launch)]
    public void DecideLaunch_CoversAllBranches(
        bool enabled,
        bool alreadyRunning,
        string? exePath,
        ConsoleLaunchDecision expected)
    {
        Assert.Equal(expected, ConsoleLaunchResolver.DecideLaunch(enabled, alreadyRunning, exePath));
    }

    [Theory]
    [InlineData(false, false, false, false, false, false, ConsoleToggleDecision.Launch)]
    [InlineData(true, false, false, false, false, false, ConsoleToggleDecision.None)]
    [InlineData(true, true, false, false, false, false, ConsoleToggleDecision.ShowAndFocus)]
    [InlineData(true, true, true, true, false, false, ConsoleToggleDecision.ShowAndFocus)]
    [InlineData(true, true, true, false, true, false, ConsoleToggleDecision.MinimizeAndFocusGame)]
    [InlineData(true, true, true, false, true, true, ConsoleToggleDecision.MinimizeAndFocusGame)]
    [InlineData(true, true, true, false, false, true, ConsoleToggleDecision.ShowAndFocus)]
    [InlineData(true, true, true, false, false, false, ConsoleToggleDecision.MinimizeAndFocusGame)]
    public void DecideToggle_CoversAllStates(
        bool isRunning,
        bool hasWindow,
        bool isVisible,
        bool isMinimized,
        bool isForeground,
        bool isOverlapped,
        ConsoleToggleDecision expected)
    {
        Assert.Equal(
            expected,
            ConsoleLaunchResolver.DecideToggle(isRunning, hasWindow, isVisible, isMinimized, isForeground, isOverlapped));
    }

    [Fact]
    public void RectsOverlap_DetectsIntersectionAndDisjointSideBySide()
    {
        Assert.True(ConsoleLaunchResolver.RectsOverlap(1286, 0, 1920, 1040, 0, 0, 1920, 1080));
        Assert.False(ConsoleLaunchResolver.RectsOverlap(1286, 0, 1920, 1040, 0, 0, 1286, 1040));
        Assert.False(ConsoleLaunchResolver.RectsOverlap(0, 0, 100, 100, 200, 200, 300, 300));
    }

    [Theory]
    [InlineData("BackQuote", true, 0xC0)]
    [InlineData("Tilde", true, 0xC0)]
    [InlineData("F8", true, 0x77)]
    [InlineData("F12", true, 0x7B)]
    [InlineData("Alpha1", true, 0x31)]
    [InlineData("Q", true, 0x51)]
    [InlineData("None", false, 0)]
    [InlineData("", false, 0)]
    [InlineData("UnknownKey", false, 0)]
    public void TryMapKeyCodeToVirtualKey_MapsExpectedKeys(string keyName, bool expectedOk, int expectedVk)
    {
        bool ok = ConsoleLaunchResolver.TryMapKeyCodeToVirtualKey(keyName, out int vk);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedVk, vk);
    }
}

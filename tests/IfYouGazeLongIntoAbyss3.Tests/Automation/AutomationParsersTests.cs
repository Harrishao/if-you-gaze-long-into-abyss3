using IfYouGazeLongIntoAbyss3.Automation.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Automation;

public class AutomationParsersTests
{
    [Theory]
    [InlineData("3/3", 3, 3)]
    [InlineData("0/3", 0, 3)]
    [InlineData(" 2 / 5 ", 2, 5)]
    [InlineData("10/10", 10, 10)]
    public void TryParseFraction_ParsesValidFractions(string raw, int expectedCurrent, int expectedMax)
    {
        bool ok = AutomationParsers.TryParseFraction(raw, out int current, out int max);

        Assert.True(ok);
        Assert.Equal(expectedCurrent, current);
        Assert.Equal(expectedMax, max);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("3")]
    [InlineData("3/")]
    [InlineData("/3")]
    [InlineData("3/3/3")]
    [InlineData("-1/3")]
    [InlineData("1/-3")]
    [InlineData("abc/3")]
    public void TryParseFraction_ReturnsFalseForInvalidInputs(string? raw)
    {
        bool ok = AutomationParsers.TryParseFraction(raw, out int current, out int max);

        Assert.False(ok);
        Assert.Equal(0, current);
        Assert.Equal(0, max);
    }
}

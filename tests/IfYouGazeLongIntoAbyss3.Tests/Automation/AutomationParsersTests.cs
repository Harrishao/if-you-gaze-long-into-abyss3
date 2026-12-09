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

    [Theory]
    [InlineData("ウェブブラウザを起動して、お知らせを確認します。<br>よろしいですか？")]
    [InlineData("ブラウザでお知らせを開きます。よろしいですか？")]
    [InlineData("将启动浏览器确认公告，确定吗？")]
    public void IsBrowserNewsConfirmText_ReturnsTrueForBrowserNewsPrompts(string bodyText)
    {
        Assert.True(AutomationParsers.IsBrowserNewsConfirmText(bodyText));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("スタミナを回復します。よろしいですか？")]
    [InlineData("ウェブブラウザを起動して利用規約を確認します。")]
    [InlineData("お知らせを更新しました。")]
    [InlineData("确定要购买此商品吗？")]
    public void IsBrowserNewsConfirmText_ReturnsFalseForNonBrowserNewsPrompts(string? bodyText)
    {
        Assert.False(AutomationParsers.IsBrowserNewsConfirmText(bodyText));
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData(" 0 ", true)]
    [InlineData("0\n", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("100", false)]
    [InlineData("00", false)]
    [InlineData("12,800", false)]
    public void IsZeroCostText_MatchesExactZeroOnly(string? raw, bool expected)
    {
        Assert.Equal(expected, AutomationParsers.IsZeroCostText(raw));
    }
}

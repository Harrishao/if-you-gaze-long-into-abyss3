using System;
using System.Globalization;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public static class AutomationParsers
{
    public static bool TryParseFraction(string? raw, out int current, out int max)
    {
        current = 0;
        max = 0;

        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string[] parts = raw.Split('/');
        if (parts.Length != 2)
        {
            return false;
        }

        string left = parts[0].Trim();
        string right = parts[1].Trim();
        if (left.Length == 0 || right.Length == 0)
        {
            return false;
        }

        if (!int.TryParse(left, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedCurrent) ||
            !int.TryParse(right, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedMax))
        {
            return false;
        }

        if (parsedCurrent < 0 || parsedMax < 0)
        {
            return false;
        }

        current = parsedCurrent;
        max = parsedMax;
        return true;
    }

    public static bool IsBrowserNewsConfirmText(string? bodyText)
    {
        if (string.IsNullOrWhiteSpace(bodyText))
        {
            return false;
        }

        bool isJapanesePrompt =
            (bodyText.Contains("ウェブブラウザ", StringComparison.Ordinal) ||
             bodyText.Contains("ブラウザ", StringComparison.Ordinal)) &&
            bodyText.Contains("お知らせ", StringComparison.Ordinal);

        bool isChinesePrompt =
            bodyText.Contains("浏览器", StringComparison.Ordinal) &&
            bodyText.Contains("公告", StringComparison.Ordinal);

        return isJapanesePrompt || isChinesePrompt;
    }

    public static bool IsZeroCostText(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) &&
        string.Equals(raw.Trim(), "0", StringComparison.Ordinal);
}

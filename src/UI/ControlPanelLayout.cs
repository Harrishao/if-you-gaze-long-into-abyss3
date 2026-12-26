using System;

namespace IfYouGazeLongIntoAbyss3.UI;

public readonly record struct ControlPanelRect(float X, float Y, float Width, float Height)
{
    public bool ContainsGuiPoint(float x, float y) =>
        x >= X && x <= X + Width && y >= Y && y <= Y + Height;
}

public static class ControlPanelLayout
{
    // Rects include the one-unit border so the visible panel and UGUI blocker match.
    public const float Border = 1f;
    public const float PanelWidth = 306f;
    public const float HeaderHeight = 26f;
    public const float HeaderContentHeight = 20f;
    public const float Pad = 12f;
    public const float ArrowButtonSize = 18f;
    public const float SectionTitleHeight = 16f;
    public const float ToggleRowStep = 28f;
    public const float ButtonHeight = 32f;
    public const float StatusHeight = 82f;
    public const float SlStatusHeight = 36f;
    public const float SummaryHeight = 66f;

    private const float ExpandedBodyHeight =
        8f +
        SectionTitleHeight + 2f + 6f * ToggleRowStep + 2f + ButtonHeight + 6f + 8f +
        SectionTitleHeight + 2f + 2f * ToggleRowStep + 2f + ButtonHeight + 6f + 8f +
        SectionTitleHeight + 2f + 2f * ToggleRowStep + 2f + SlStatusHeight + 6f + 8f +
        30f + 8f + StatusHeight + Pad;

    public static ControlPanelRect ComputePanelRect(
        float rawX, float rawY, float screenWidth, float screenHeight,
        bool isCollapsed, bool hasSummary)
    {
        float height = HeaderHeight + (isCollapsed ? 0f : ExpandedBodyHeight + (hasSummary ? 4f + SummaryHeight : 0f));
        return new ControlPanelRect(
            Math.Clamp(rawX, 0f, Math.Max(0f, screenWidth - PanelWidth)),
            Math.Clamp(rawY, 0f, Math.Max(0f, screenHeight - height)),
            PanelWidth, height);
    }

    public static ControlPanelRect GetHeaderRect(ControlPanelRect panel) =>
        new(panel.X, panel.Y, panel.Width, HeaderHeight);

    public static ControlPanelRect GetCollapseButtonRect(ControlPanelRect panel) =>
        new(panel.X + panel.Width - Border - Pad - ArrowButtonSize,
            panel.Y + (HeaderHeight - ArrowButtonSize) * 0.5f,
            ArrowButtonSize, ArrowButtonSize);

    public static bool ContainsInputScreenPoint(ControlPanelRect panel, float screenHeight, float x, float y) =>
        panel.ContainsGuiPoint(x, screenHeight - y);
}

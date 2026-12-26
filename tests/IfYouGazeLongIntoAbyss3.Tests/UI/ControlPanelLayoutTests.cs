using IfYouGazeLongIntoAbyss3.UI;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.UI;

public sealed class ControlPanelLayoutTests
{
    [Theory]
    [InlineData(true, false, 26f)]
    [InlineData(true, true, 26f)]
    [InlineData(false, false, 648f)]
    [InlineData(false, true, 718f)]
    public void PanelHeight_TracksCollapseAndSummary(bool collapsed, bool summary, float height)
    {
        var panel = ControlPanelLayout.ComputePanelRect(15f, 15f, 1920f, 1080f, collapsed, summary);
        Assert.Equal(new ControlPanelRect(15f, 15f, 306f, height), panel);
    }

    [Theory]
    [InlineData(720f, false, false, 72f)]
    [InlineData(720f, false, true, 2f)]
    [InlineData(720f, true, true, 694f)]
    [InlineData(480f, false, true, 0f)]
    public void Clamp_KeepsPanelInViewOrAnchorsAnOversizedPanelAtTop(
        float screenHeight, bool collapsed, bool summary, float expectedY)
    {
        var panel = ControlPanelLayout.ComputePanelRect(2000f, 2000f, 1280f, screenHeight, collapsed, summary);
        Assert.Equal(974f, panel.X);
        Assert.Equal(expectedY, panel.Y);
        Assert.True(panel.Y + ControlPanelLayout.HeaderHeight <= screenHeight);
    }

    [Fact]
    public void Clamp_NegativeCoordinatesAndNarrowScreen()
    {
        Assert.Equal(0f, ControlPanelLayout.ComputePanelRect(-100f, -50f, 1280f, 720f, false, false).X);
        Assert.Equal(0f, ControlPanelLayout.ComputePanelRect(-100f, -50f, 1280f, 720f, false, false).Y);
        Assert.Equal(0f, ControlPanelLayout.ComputePanelRect(100f, 100f, 200f, 20f, true, true).X);
        Assert.Equal(0f, ControlPanelLayout.ComputePanelRect(100f, 100f, 200f, 20f, true, true).Y);
    }

    [Fact]
    public void ScreenPointHitTest_UsesTopLeftGeometryIncludingBorder()
    {
        var panel = ControlPanelLayout.ComputePanelRect(15f, 15f, 1920f, 1080f, false, false);
        Assert.True(ControlPanelLayout.ContainsInputScreenPoint(panel, 1080f, 15f, 1065f));
        Assert.True(ControlPanelLayout.ContainsInputScreenPoint(panel, 1080f, 321f, 417f));
        Assert.False(ControlPanelLayout.ContainsInputScreenPoint(panel, 1080f, 322f, 417f));
        Assert.False(ControlPanelLayout.ContainsInputScreenPoint(panel, 1080f, 321f, 416f));
    }

    [Fact]
    public void ScreenPointHitTest_CollapsedBodyDoesNotBlockAndSummaryExtendsHitArea()
    {
        var collapsed = ControlPanelLayout.ComputePanelRect(15f, 15f, 1920f, 1080f, true, true);
        var expanded = ControlPanelLayout.ComputePanelRect(15f, 15f, 1920f, 1080f, false, false);
        var summarized = ControlPanelLayout.ComputePanelRect(15f, 15f, 1920f, 1080f, false, true);
        Assert.True(ControlPanelLayout.ContainsInputScreenPoint(collapsed, 1080f, 100f, 1050f));
        Assert.False(ControlPanelLayout.ContainsInputScreenPoint(collapsed, 1080f, 100f, 980f));
        Assert.False(ControlPanelLayout.ContainsInputScreenPoint(expanded, 1080f, 100f, 380f));
        Assert.True(ControlPanelLayout.ContainsInputScreenPoint(summarized, 1080f, 100f, 380f));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Drag_OnlyHeaderExceptCollapseButtonCanBegin(bool collapsed)
    {
        var panel = ControlPanelLayout.ComputePanelRect(15f, 15f, 1920f, 1080f, collapsed, false);
        var arrow = ControlPanelLayout.GetCollapseButtonRect(panel);
        var drag = new ControlPanelDrag();
        Assert.False(drag.TryBegin(panel, 25f, 42f));
        Assert.False(drag.TryBegin(panel, 14f, 20f));
        Assert.False(drag.TryBegin(panel, arrow.X + 9f, arrow.Y + 9f));
        Assert.True(drag.TryBegin(panel, 40f, 25f));
    }

    [Fact]
    public void Drag_RetainsPointerOffsetAndClampsAndCancels()
    {
        var panel = ControlPanelLayout.ComputePanelRect(15f, 15f, 1920f, 1080f, false, false);
        var drag = new ControlPanelDrag();
        Assert.True(drag.TryBegin(panel, 40f, 25f));
        Assert.True(drag.TryMove(300f, 100f, 1920f, 1080f, false, false, out var moved));
        Assert.Equal(new ControlPanelRect(275f, 90f, 306f, 648f), moved);
        Assert.True(drag.TryMove(3000f, 3000f, 1280f, 720f, false, true, out var clamped));
        Assert.Equal(new ControlPanelRect(974f, 2f, 306f, 718f), clamped);
        drag.Cancel();
        Assert.False(drag.IsDragging);
        Assert.False(drag.TryMove(500f, 500f, 1920f, 1080f, false, false, out _));
    }
}

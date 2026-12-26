namespace IfYouGazeLongIntoAbyss3.UI;

// Managed state, shared by IMGUI geometry and testable without game assemblies.
public sealed class ControlPanelDrag
{
    private float _offsetX;
    private float _offsetY;

    public bool IsDragging { get; private set; }

    public bool TryBegin(ControlPanelRect panel, float x, float y)
    {
        if (!ControlPanelLayout.GetHeaderRect(panel).ContainsGuiPoint(x, y) ||
            ControlPanelLayout.GetCollapseButtonRect(panel).ContainsGuiPoint(x, y))
        {
            return false;
        }

        _offsetX = x - panel.X;
        _offsetY = y - panel.Y;
        IsDragging = true;
        return true;
    }

    public bool TryMove(float x, float y, float screenWidth, float screenHeight,
        bool isCollapsed, bool hasSummary, out ControlPanelRect panel)
    {
        if (!IsDragging)
        {
            panel = default;
            return false;
        }

        panel = ControlPanelLayout.ComputePanelRect(
            x - _offsetX, y - _offsetY, screenWidth, screenHeight, isCollapsed, hasSummary);
        return true;
    }

    public void Cancel() => IsDragging = false;
}

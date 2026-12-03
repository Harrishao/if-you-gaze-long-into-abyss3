using IfYouGazeLongIntoAbyss3.Diagnostics;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Diagnostics;

public class UiDumpFormatterTests
{
    [Fact]
    public void BuildHierarchyPath_JoinsNonEmptySegmentsWithSlash()
    {
        var path = UiDumpFormatter.BuildHierarchyPath(new[] { "Engine", "", "   ", "View", "Canvas", "Button_QuestSelect" });

        Assert.Equal("Engine/View/Canvas/Button_QuestSelect", path);
    }

    [Fact]
    public void BuildHierarchyPath_ReturnsEmptyStringWhenNoValidSegments()
    {
        var path = UiDumpFormatter.BuildHierarchyPath(new[] { "", "  " });

        Assert.Equal(string.Empty, path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \r\n  ")]
    public void NormalizeSingleLineText_ReturnsNullForNullOrWhitespace(string? raw)
    {
        Assert.Null(UiDumpFormatter.NormalizeSingleLineText(raw));
    }

    [Fact]
    public void NormalizeSingleLineText_EscapesNewlinesAndTrims()
    {
        var normalized = UiDumpFormatter.NormalizeSingleLineText("  Line1\r\nLine2\rLine3\nLine4  ");

        Assert.Equal("Line1\\nLine2\\nLine3\\nLine4", normalized);
    }

    [Fact]
    public void NormalizeSingleLineText_TruncatesWithEllipsisWhenExceedingMaxLength()
    {
        var normalized = UiDumpFormatter.NormalizeSingleLineText("ABCDEFGHIJ", maxLength: 5);

        Assert.Equal("ABCDE...", normalized);
    }

    [Fact]
    public void NormalizeSingleLineText_DoesNotTruncateAtExactMaxLength()
    {
        var normalized = UiDumpFormatter.NormalizeSingleLineText("ABCDE", maxLength: 5);

        Assert.Equal("ABCDE", normalized);
    }

    [Fact]
    public void NormalizeSingleLineText_ThrowsWhenMaxLengthNegative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UiDumpFormatter.NormalizeSingleLineText("ABC", maxLength: -1));
    }

    [Fact]
    public void NormalizeSingleLineText_AllowsZeroMaxLengthWithEllipsis()
    {
        Assert.Equal("...", UiDumpFormatter.NormalizeSingleLineText("ABC", maxLength: 0));
    }

    [Fact]
    public void SelectInteractiveContainerIndex_ThrowsWhenLeafToRootNullOrMaxStepsNegative()
    {
        Assert.Throws<ArgumentNullException>(() => UiDumpFormatter.SelectInteractiveContainerIndex(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => UiDumpFormatter.SelectInteractiveContainerIndex(Array.Empty<UiAncestorCandidate>(), maxStepsUp: -1));
    }

    [Fact]
    public void SelectInteractiveContainerIndex_ReturnsMinusOneWhenEmpty()
    {
        var index = UiDumpFormatter.SelectInteractiveContainerIndex(Array.Empty<UiAncestorCandidate>());

        Assert.Equal(-1, index);
    }

    [Fact]
    public void SelectInteractiveContainerIndex_WalksPastRaycastReceiverToAppButton()
    {
        var chain = new[]
        {
            new UiAncestorCandidate("RaycastReceiver", "Engine/View/Canvas/Front/GlobalMenu/RootUI/Footer/BgS2/Button_QuestSelect/RaycastReceiver", new[] { "Absl.UI.RaycastReceiver" }, null),
            new UiAncestorCandidate("Button_QuestSelect", "Engine/View/Canvas/Front/GlobalMenu/RootUI/Footer/BgS2/Button_QuestSelect", new[] { "UnityEngine.UI.Image", "Project.AppButton" }, null, true),
            new UiAncestorCandidate("BgS2", "Engine/View/Canvas/Front/GlobalMenu/RootUI/Footer/BgS2", new[] { "UnityEngine.UI.HorizontalLayoutGroup" }, null)
        };

        var index = UiDumpFormatter.SelectInteractiveContainerIndex(chain);

        Assert.Equal(1, index);
    }

    [Fact]
    public void SelectInteractiveContainerIndex_WalksPastDeepDotAbyssWrappersToEnclosingAppButton()
    {
        var chain = new[]
        {
            new UiAncestorCandidate("TextNormal", "Footer/Button_QuestSelect/RootUI/Parts/TextNormal", new[] { "TMPro.TextMeshProUGUI", "Project.LocalizeText" }, "冒险"),
            new UiAncestorCandidate("Parts", "Footer/Button_QuestSelect/RootUI/Parts", new[] { "Project.ToggleObject" }, null),
            new UiAncestorCandidate("RootUI", "Footer/Button_QuestSelect/RootUI", new[] { "Project.ToggleColor" }, null),
            new UiAncestorCandidate("Button_QuestSelect", "Footer/Button_QuestSelect", new[] { "UnityEngine.UI.Image", "Project.AppButton" }, null, true),
            new UiAncestorCandidate("Footer", "Footer", new[] { "UnityEngine.Canvas" }, null)
        };

        var index = UiDumpFormatter.SelectInteractiveContainerIndex(chain);

        Assert.Equal(3, index);
    }

    [Fact]
    public void SelectInteractiveContainerIndex_MatchesCustomGameViewComponentWhenNoButtonExists()
    {
        var chain = new[]
        {
            new UiAncestorCandidate("Icon", "Shop/ScrollView/Viewport/Content/CellView(Clone)/Icon", new[] { "UnityEngine.UI.Image" }, null),
            new UiAncestorCandidate("Frame", "Shop/ScrollView/Viewport/Content/CellView(Clone)/Frame", new[] { "Project.ToggleObject" }, null),
            new UiAncestorCandidate("CellView(Clone)", "Shop/ScrollView/Viewport/Content/CellView(Clone)", new[] { "Project.Shop.ShopItemCellView" }, null),
            new UiAncestorCandidate("Content", "Shop/ScrollView/Viewport/Content", new[] { "UnityEngine.UI.VerticalLayoutGroup" }, null)
        };

        var index = UiDumpFormatter.SelectInteractiveContainerIndex(chain);

        Assert.Equal(2, index);
    }

    [Fact]
    public void SelectInteractiveContainerIndex_StopsAtCanvasBoundaryAndFallsBackToZero()
    {
        var chain = new[]
        {
            new UiAncestorCandidate("Icon", "Canvas/Icon", new[] { "UnityEngine.UI.Image" }, null),
            new UiAncestorCandidate("Canvas", "Canvas", new[] { "UnityEngine.Canvas" }, null),
            new UiAncestorCandidate("OuterButton", "OuterButton", new[] { "Project.AppButton" }, null, true)
        };

        var index = UiDumpFormatter.SelectInteractiveContainerIndex(chain);

        Assert.Equal(0, index);
    }

    [Fact]
    public void SelectInteractiveContainerIndex_FallsBackToImmediateParentWhenNoInteractiveOrCustomMatch()
    {
        var chain = new[]
        {
            new UiAncestorCandidate("Icon", "Root/Container/Icon", new[] { "UnityEngine.UI.Image" }, null),
            new UiAncestorCandidate("Container", "Root/Container", new[] { "UnityEngine.UI.Image" }, null),
            new UiAncestorCandidate("Root", "Root", new[] { "UnityEngine.Canvas" }, null)
        };

        var index = UiDumpFormatter.SelectInteractiveContainerIndex(chain);

        Assert.Equal(1, index);
    }

    [Fact]
    public void SelectInteractiveContainerIndex_ReturnsZeroForSingleLeafWithoutMatch()
    {
        var chain = new[]
        {
            new UiAncestorCandidate("Leaf", "Leaf", new[] { "UnityEngine.UI.Image" }, null)
        };

        var index = UiDumpFormatter.SelectInteractiveContainerIndex(chain);

        Assert.Equal(0, index);
    }

    [Fact]
    public void SelectInteractiveContainerIndex_RespectsMaxStepsUpCutoff()
    {
        var chain = new[]
        {
            new UiAncestorCandidate("Leaf", "A/B/C/D/Leaf", new[] { "UnityEngine.UI.Image" }, null),
            new UiAncestorCandidate("D", "A/B/C/D", new[] { "UnityEngine.UI.Image" }, null),
            new UiAncestorCandidate("C", "A/B/C", new[] { "UnityEngine.UI.Image" }, null),
            new UiAncestorCandidate("B", "A/B", new[] { "UnityEngine.UI.Image" }, null),
            new UiAncestorCandidate("A", "A", new[] { "Project.AppButton" }, null, true)
        };

        var index = UiDumpFormatter.SelectInteractiveContainerIndex(chain, maxStepsUp: 3);

        Assert.Equal(1, index);
    }

    [Fact]
    public void SelectInteractiveContainerIndex_SupportsMaxStepsUpZero()
    {
        var chain = new[]
        {
            new UiAncestorCandidate("Leaf", "A/Leaf", new[] { "UnityEngine.UI.Image" }, null),
            new UiAncestorCandidate("A", "A", new[] { "Project.AppButton" }, null, true)
        };

        Assert.Equal(0, UiDumpFormatter.SelectInteractiveContainerIndex(chain, maxStepsUp: 0));
    }

    [Fact]
    public void SelectInteractiveContainerIndex_PrefersEnclosingAppButtonOverCloserCustomComponent()
    {
        var chain = new[]
        {
            new UiAncestorCandidate("Label", "Root/Btn/CustomChild/Label", new[] { "TMPro.TextMeshProUGUI" }, "Start"),
            new UiAncestorCandidate("CustomChild", "Root/Btn/CustomChild", new[] { "Project.CustomBadgeView" }, null),
            new UiAncestorCandidate("Btn", "Root/Btn", new[] { "UnityEngine.UI.Image", "Project.AppButton" }, null, true)
        };

        Assert.Equal(2, UiDumpFormatter.SelectInteractiveContainerIndex(chain));
    }

    [Fact]
    public void FormatReport_FormatsEmptyHitsScenesPagesAndInvariantCoordinates()
    {
        var snapshot = new UiDumpSnapshot(
            Timestamp: "2026-12-03 19:45:00",
            ScreenWidth: 1920,
            ScreenHeight: 1080,
            MouseX: 640.25f,
            MouseY: 360.5f,
            ActiveScenes: Array.Empty<string>(),
            ActivePages: Array.Empty<string>(),
            RaycastHits: Array.Empty<UiRaycastHitInfo>(),
            AncestorChain: Array.Empty<UiAncestorCandidate>(),
            ContainerPath: null,
            ContainerSubtree: Array.Empty<UiChildNodeSummary>());

        string report = UiDumpFormatter.FormatReport(snapshot);

        Assert.Contains("========== [UI DUMP 2026-12-03 19:45:00] ==========", report);
        Assert.Contains("Mouse: (640.25, 360.5) | Screen: 1920x1080", report);
        Assert.Contains("ActiveScenes: (none detected)", report);
        Assert.Contains("ActivePages: (none detected)", report);
        Assert.Contains("RaycastHits (0):", report);
        Assert.Contains("  (无 UI 射线命中)", report);
        Assert.Contains("===================================================", report);
    }

    [Fact]
    public void FormatReport_IncludesDotAbyssScenesPagesHitsAncestorsAndSubtree()
    {
        var snapshot = new UiDumpSnapshot(
            Timestamp: "2026-12-03 19:46:00",
            ScreenWidth: 1920,
            ScreenHeight: 1080,
            MouseX: 960f,
            MouseY: 540f,
            ActiveScenes: new[] { "Home*", "Engine" },
            ActivePages: new[] { "GlobalMenu", "PopupService/NormalRoot/Popup_Confirm(Clone)" },
            RaycastHits: new[]
            {
                new UiRaycastHitInfo(
                    Index: 0,
                    FullPath: "Engine/View/Canvas/Front/PopupService/NormalRoot/Popup_Confirm(Clone)/Box/Button_Confirm/RaycastReceiver",
                    IsActiveInHierarchy: true,
                    Depth: 24,
                    SortingLayer: 0,
                    SortingOrder: 100,
                    Components: new[] { "Absl.UI.RaycastReceiver" },
                    TextSummary: null,
                    ButtonInteractable: null),
                new UiRaycastHitInfo(
                    Index: 1,
                    FullPath: "Engine/View/Canvas/Front/PopupService/NormalRoot/Popup_Confirm(Clone)/Box/Button_Confirm",
                    IsActiveInHierarchy: true,
                    Depth: 22,
                    SortingLayer: 0,
                    SortingOrder: 100,
                    Components: new[] { "UnityEngine.UI.Image", "Project.AppButton" },
                    TextSummary: "确定",
                    ButtonInteractable: true)
            },
            AncestorChain: new[]
            {
                new UiAncestorCandidate(
                    "RaycastReceiver",
                    "Engine/View/Canvas/Front/PopupService/NormalRoot/Popup_Confirm(Clone)/Box/Button_Confirm/RaycastReceiver",
                    new[] { "Absl.UI.RaycastReceiver" },
                    null),
                new UiAncestorCandidate(
                    "EmptyWrapper",
                    "Engine/View/Canvas/Front/PopupService/NormalRoot/Popup_Confirm(Clone)/Box/EmptyWrapper",
                    Array.Empty<string>(),
                    null),
                new UiAncestorCandidate(
                    "Button_Confirm",
                    "Engine/View/Canvas/Front/PopupService/NormalRoot/Popup_Confirm(Clone)/Box/Button_Confirm",
                    new[] { "UnityEngine.UI.Image", "Project.AppButton" },
                    "确定",
                    true)
            },
            ContainerPath: "Engine/View/Canvas/Front/PopupService/NormalRoot/Popup_Confirm(Clone)/Box/Button_Confirm",
            ContainerSubtree: new[]
            {
                new UiChildNodeSummary(".", true, true, new[] { "UnityEngine.UI.Image", "Project.AppButton" }, null, true),
                new UiChildNodeSummary("RootUI/Parts/TextNormal", true, true, new[] { "TMPro.TextMeshProUGUI", "Project.LocalizeText" }, "确定", null),
                new UiChildNodeSummary("RootUI/Parts/TextDisabled", false, false, new[] { "TMPro.TextMeshProUGUI", "Project.LocalizeText" }, "不可点击", null),
                new UiChildNodeSummary("RootUI/Parts/TextDisabled/Icon", true, false, new[] { "UnityEngine.UI.Image" }, null, null)
            });

        string report = UiDumpFormatter.FormatReport(snapshot);

        Assert.Contains("ActiveScenes: Home*, Engine", report);
        Assert.Contains("ActivePages: GlobalMenu, PopupService/NormalRoot/Popup_Confirm(Clone)", report);
        Assert.Contains("RaycastHits (2):", report);
        Assert.Contains("#0 Engine/View/Canvas/Front/PopupService/NormalRoot/Popup_Confirm(Clone)/Box/Button_Confirm/RaycastReceiver", report);
        Assert.Contains("Depth=24, Layer=0, Order=100", report);
        Assert.Contains("#1 Engine/View/Canvas/Front/PopupService/NormalRoot/Popup_Confirm(Clone)/Box/Button_Confirm", report);
        Assert.Contains("[UnityEngine.UI.Image, Project.AppButton] | Button(interactable=True) | Text=\"确定\"", report);
        Assert.Contains("AncestorChain:", report);
        Assert.DoesNotContain("EmptyWrapper", report);
        Assert.Contains("Button_Confirm | [UnityEngine.UI.Image, Project.AppButton] | Button(interactable=True) | Text=\"确定\"", report);
        Assert.Contains("ContainerSubtree [Engine/View/Canvas/Front/PopupService/NormalRoot/Popup_Confirm(Clone)/Box/Button_Confirm]:", report);
        Assert.Contains("[ACTIVE] RootUI/Parts/TextNormal", report);
        Assert.Contains("[inactive] RootUI/Parts/TextDisabled", report);
        Assert.Contains("[inactive (self=true)] RootUI/Parts/TextDisabled/Icon", report);
    }
}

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

    [Fact]
    public void SelectInteractiveContainerIndex_SkipsUniRxTriggersToMatchGameController()
    {
        var chain = new[]
        {
            new UiAncestorCandidate("ColliderNode", "Home/CharaRoot/Chara01/ColliderNode", new[] { "UnityEngine.BoxCollider", "UniRx.Triggers.ObservableDestroyTrigger" }, null),
            new UiAncestorCandidate("Chara01", "Home/CharaRoot/Chara01", new[] { "Project.Home.AI.HomeCharacterViewController" }, null),
            new UiAncestorCandidate("CharaRoot", "Home/CharaRoot", new[] { "Project.Home.AI.HomeCharacterController" }, null)
        };

        var index = UiDumpFormatter.SelectInteractiveContainerIndex(chain);

        Assert.Equal(1, index);
    }

    [Fact]
    public void CollapsePopupTexts_DeduplicatesSameParentTriplicateButtonTextsWhileKeepingDistinctSiblings()
    {
        var raw = new[]
        {
            new UiPopupTextEntry("Box/Title", "  確認\r\nタイトル  "),
            new UiPopupTextEntry("Box/Label/Layout/Text", "挑戦回数"),
            new UiPopupTextEntry("Box/Label/Layout/Text", "3/3"),
            new UiPopupTextEntry("Box/BtnConfirm/RootUI/Parts/TextDisabled", "決定"),
            new UiPopupTextEntry("Box/BtnConfirm/RootUI/Parts/TextNormal", "決定"),
            new UiPopupTextEntry("Box/BtnConfirm/RootUI/Parts/TextSelected", "決定"),
            new UiPopupTextEntry("Box/Empty", "   ")
        };

        var collapsed = UiDumpFormatter.CollapsePopupTexts(raw, maxEntries: 10);

        Assert.Equal(4, collapsed.Count);
        Assert.Equal(new UiPopupTextEntry("Box/Title", "確認\\nタイトル"), collapsed[0]);
        Assert.Equal(new UiPopupTextEntry("Box/Label/Layout/Text", "挑戦回数"), collapsed[1]);
        Assert.Equal(new UiPopupTextEntry("Box/Label/Layout/Text", "3/3"), collapsed[2]);
        Assert.Equal("決定", collapsed[3].Text);
    }

    [Fact]
    public void CollapsePopupTexts_PreservesDistinctNamedSiblingsWithEqualValueWhileCollapsingStateVariants()
    {
        var raw = new[]
        {
            new UiPopupTextEntry("Box/Count/Current", "3"),
            new UiPopupTextEntry("Box/Count/Max", "3"),
            new UiPopupTextEntry("Box/Btn/RootUI/Parts/TextDisabled", "決定"),
            new UiPopupTextEntry("Box/Btn/RootUI/Parts/TextNormal", "決定"),
            new UiPopupTextEntry("Box/Btn/RootUI/Parts/TextSelected", "決定")
        };

        var collapsed = UiDumpFormatter.CollapsePopupTexts(raw, maxEntries: 10);

        Assert.Equal(3, collapsed.Count);
        Assert.Equal(new UiPopupTextEntry("Box/Count/Current", "3"), collapsed[0]);
        Assert.Equal(new UiPopupTextEntry("Box/Count/Max", "3"), collapsed[1]);
        Assert.Equal("決定", collapsed[2].Text);
    }

    [Fact]
    public void CollapsePopupTexts_RespectsMaxEntriesAndValidatesArguments()
    {
        Assert.Throws<ArgumentNullException>(() => UiDumpFormatter.CollapsePopupTexts(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => UiDumpFormatter.CollapsePopupTexts(Array.Empty<UiPopupTextEntry>(), maxEntries: -1));

        var raw = new[]
        {
            new UiPopupTextEntry("A", "1"),
            new UiPopupTextEntry("B", "2"),
            new UiPopupTextEntry("C", "3")
        };

        var limited = UiDumpFormatter.CollapsePopupTexts(raw, maxEntries: 2);
        Assert.Equal(2, limited.Count);
        Assert.Empty(UiDumpFormatter.CollapsePopupTexts(raw, maxEntries: 0));
    }

    [Fact]
    public void BuildHierarchyPath_ThrowsWhenInputNull()
    {
        Assert.Throws<ArgumentNullException>(() => UiDumpFormatter.BuildHierarchyPath(null!));
    }

    [Fact]
    public void FormatReport_ThrowsWhenSnapshotNull()
    {
        Assert.Throws<ArgumentNullException>(() => UiDumpFormatter.FormatReport(null!));
    }

    [Fact]
    public void FormatReport_ShowsEmptyWorldHitsWhenBothUiAndWorldHitsAreEmpty()
    {
        var snapshot = new UiDumpSnapshot(
            Timestamp: "2026-12-04 12:00:00",
            ScreenWidth: 1294,
            ScreenHeight: 1018,
            MouseX: 562f,
            MouseY: 599f,
            ActiveScenes: new[] { "Home*" },
            ActivePages: new[] { "GlobalMenu" },
            RaycastHits: Array.Empty<UiRaycastHitInfo>(),
            AncestorChain: Array.Empty<UiAncestorCandidate>(),
            ContainerPath: null,
            ContainerSubtree: Array.Empty<UiChildNodeSummary>(),
            WorldHits: Array.Empty<UiWorldHitInfo>());

        string report = UiDumpFormatter.FormatReport(snapshot);

        Assert.Contains("RaycastHits (0):", report);
        Assert.Contains("WorldHits (0):", report);
        Assert.Contains("  (无世界空间射线命中)", report);
    }

    [Fact]
    public void FormatReport_OmitsEmptyWorldHitsSectionWhenUiRaycastHitExists()
    {
        var snapshot = new UiDumpSnapshot(
            Timestamp: "2026-12-04 12:01:00",
            ScreenWidth: 1294,
            ScreenHeight: 1018,
            MouseX: 776f,
            MouseY: 191f,
            ActiveScenes: new[] { "Home*" },
            ActivePages: new[] { "GlobalMenu" },
            RaycastHits: new[]
            {
                new UiRaycastHitInfo(0, "Canvas/Btn/Ray", true, 10, 0, 0, new[] { "Absl.UI.RaycastReceiver" }, null, null)
            },
            AncestorChain: Array.Empty<UiAncestorCandidate>(),
            ContainerPath: null,
            ContainerSubtree: Array.Empty<UiChildNodeSummary>(),
            WorldHits: Array.Empty<UiWorldHitInfo>());

        string report = UiDumpFormatter.FormatReport(snapshot);

        Assert.DoesNotContain("WorldHits", report);
    }

    [Fact]
    public void FormatReport_FormatsWorldHitsExtraInfoAndButtonRaycastState()
    {
        var snapshot = new UiDumpSnapshot(
            Timestamp: "2026-12-04 12:02:00",
            ScreenWidth: 1294,
            ScreenHeight: 1018,
            MouseX: 562f,
            MouseY: 599f,
            ActiveScenes: new[] { "Home*" },
            ActivePages: new[] { "GlobalMenu" },
            RaycastHits: Array.Empty<UiRaycastHitInfo>(),
            AncestorChain: new[]
            {
                new UiAncestorCandidate(
                    "Chara_01",
                    "Home/CharaParent/Chara_01",
                    new[] { "Project.Home.AI.HomeCharacterViewController" },
                    null,
                    ButtonInteractable: null,
                    ButtonRaycastActive: null,
                    ExtraInfo: "HomeChara(EventType=Limited, HasEvent=True)")
            },
            ContainerPath: "Home/CharaParent/Chara_01",
            ContainerSubtree: new[]
            {
                new UiChildNodeSummary(
                    "Emote/Icon",
                    true,
                    true,
                    new[] { "UnityEngine.SpriteRenderer" },
                    "EVENT",
                    ButtonInteractable: true,
                    ButtonRaycastActive: false,
                    ExtraInfo: "Sprite=\"icon_event\"")
            },
            WorldHits: new[]
            {
                new UiWorldHitInfo(
                    Index: 0,
                    HitKind: "HomeCharaTap",
                    CameraName: "HomeCamera",
                    Distance: 12.346f,
                    FullPath: "Home/CharaParent/Chara_01",
                    IsActiveInHierarchy: true,
                    Components: new[] { "Project.Home.AI.HomeCharacterViewController" },
                    TextSummary: null,
                    ButtonInteractable: null,
                    ButtonRaycastActive: null,
                    ExtraInfo: "HomeChara(EventType=Limited, HasEvent=True)")
            });

        string report = UiDumpFormatter.FormatReport(snapshot);

        Assert.Contains("WorldHits (1):", report);
        Assert.Contains("#0 Home/CharaParent/Chara_01", report);
        Assert.Contains("[ACTIVE] Kind=HomeCharaTap, Camera=HomeCamera, Dist=12.35", report);
        Assert.Contains("[Project.Home.AI.HomeCharacterViewController] | HomeChara(EventType=Limited, HasEvent=True)", report);
        Assert.Contains("Button(interactable=True, raycast=False) | Sprite=\"icon_event\" | Text=\"EVENT\"", report);
    }

    [Fact]
    public void FormatReport_FormatsTopPopupSummaryWithTextsAndButtons()
    {
        var popup = new UiPopupSummary(
            PopupPath: "Engine/View/Canvas/Front/PopupService/NormalRoot/Popup_QuestDetail_Disaster(Clone)",
            Components: new[] { "Project.Disaster.DisasterQuestDetailPopup", "Project.PopupBaseButtonGroup" },
            VisibleTexts: new[]
            {
                new UiPopupTextEntry("Box/Contents/Title", "災厄迎撃"),
                new UiPopupTextEntry("Box/Contents/Power", "125000")
            },
            Buttons: new[]
            {
                new UiPopupButtonSummary("Box/Contents/Popup_ButtonSet3/Button_Skip", true, false, false, "スキップ"),
                new UiPopupButtonSummary("Box/Contents/Popup_ButtonSet3/Button_Confirm", true, true, true, "出撃")
            });

        var snapshot = new UiDumpSnapshot(
            Timestamp: "2026-12-04 12:03:00",
            ScreenWidth: 1294,
            ScreenHeight: 1018,
            MouseX: 793f,
            MouseY: 209f,
            ActiveScenes: new[] { "DisasterTop*" },
            ActivePages: new[] { "GlobalMenu", "PopupService/NormalRoot/Popup_QuestDetail_Disaster(Clone)" },
            RaycastHits: Array.Empty<UiRaycastHitInfo>(),
            AncestorChain: Array.Empty<UiAncestorCandidate>(),
            ContainerPath: null,
            ContainerSubtree: Array.Empty<UiChildNodeSummary>(),
            TopPopup: popup);

        string report = UiDumpFormatter.FormatReport(snapshot);

        Assert.Contains("TopPopup [Engine/View/Canvas/Front/PopupService/NormalRoot/Popup_QuestDetail_Disaster(Clone)]:", report);
        Assert.Contains("Components: [Project.Disaster.DisasterQuestDetailPopup, Project.PopupBaseButtonGroup]", report);
        Assert.Contains("VisibleTexts (2):", report);
        Assert.Contains("- Box/Contents/Title: \"災厄迎撃\"", report);
        Assert.Contains("Buttons (2):", report);
        Assert.Contains("- [ACTIVE] Box/Contents/Popup_ButtonSet3/Button_Skip | Button(interactable=False, raycast=False) | Text=\"スキップ\"", report);
        Assert.Contains("- [ACTIVE] Box/Contents/Popup_ButtonSet3/Button_Confirm | Button(interactable=True, raycast=True) | Text=\"出撃\"", report);
    }

    [Fact]
    public void FormatReport_FormatsTopPopupWithNoComponentsAndInactiveLabellessButton()
    {
        var popup = new UiPopupSummary(
            PopupPath: "PopupService/NormalRoot/Popup_Custom(Clone)",
            Components: Array.Empty<string>(),
            VisibleTexts: Array.Empty<UiPopupTextEntry>(),
            Buttons: new[]
            {
                new UiPopupButtonSummary("Box/CloseIconBtn", false, false, null, null)
            });

        var snapshot = new UiDumpSnapshot(
            Timestamp: "2026-12-04 12:04:00",
            ScreenWidth: 1294,
            ScreenHeight: 1018,
            MouseX: 100f,
            MouseY: 100f,
            ActiveScenes: new[] { "Home*" },
            ActivePages: new[] { "PopupService/NormalRoot/Popup_Custom(Clone)" },
            RaycastHits: Array.Empty<UiRaycastHitInfo>(),
            AncestorChain: Array.Empty<UiAncestorCandidate>(),
            ContainerPath: null,
            ContainerSubtree: Array.Empty<UiChildNodeSummary>(),
            TopPopup: popup);

        string report = UiDumpFormatter.FormatReport(snapshot);

        Assert.Contains("Components: [no-components]", report);
        Assert.Contains("- [inactive] Box/CloseIconBtn | Button(interactable=False)", report);
        Assert.DoesNotContain("Text=\"", report);
    }
}

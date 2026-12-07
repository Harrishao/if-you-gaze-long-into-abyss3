using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using Project;
using Project.Common;
using Project.Disaster;
using Project.Disaster.Top;
using Project.Home;
using Project.Home.AI;
using Project.IdleExploration;
using Project.Ingame.Disaster;
using Project.Outgame;
using Project.Outgame.SkipConfirm;
using Project.QuestSelect.Top;
using Project.UnionRequest;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace IfYouGazeLongIntoAbyss3.Automation.Unity;

public static class GameStateObserver
{
    internal const string GlobalMenuPath = "Engine/View/Canvas/Front/GlobalMenu";
    internal const string GlobalFooterPath = "Engine/View/Canvas/Front/GlobalMenu/RootUI/Footer";
    internal const string PopupServicePath = "Engine/View/Canvas/Front/PopupService";
    internal const string EngineRootPath = "Engine";
    internal const string SystemViewPath = "Engine/View";
    internal const string DisasterResultNextButtonPath = "DisasterResult/UICanvas/UIRoot/UIGroup/RightContents/ButtonSet/Layout/Button_Next";

    public static GameScreenState Observe()
    {
        var (sceneKind, rawSceneName) = DetectScene();
        bool isInputBlocked = DetectInputBlocked();

        GlobalFooterViewController? footerCtrl = FindGlobalFooter(out bool hasGlobalFooter);
        bool hasGlobalBackButton = FindGlobalBackButton() != null;
        IdleRewardsBoxState idleBox = ReadIdleRewardsBoxState(footerCtrl);

        PopupBase? topPopup = ResolveTopMostPopup();
        bool topPopupIsClosing = topPopup != null && topPopup.IsClosing;
        var (popupKind, popupTypeName, hasConfirm, hasCancel, skipReady, skipMaxReady, disasterIsSpBoss) =
            InspectTopPopup(topPopup);

        IReadOnlyList<HomeGiftCandidate> homeGifts = sceneKind == GameSceneKind.Home
            ? CollectHomeGiftCandidates()
            : Array.Empty<HomeGiftCandidate>();

        int? questUnionRemaining = null;
        int? questDisasterRemaining = null;
        if (sceneKind == GameSceneKind.QuestSelect)
        {
            ReadQuestSelectCounts(out questUnionRemaining, out questDisasterRemaining);
        }

        IReadOnlyList<UnionTowerState> unionTowers = sceneKind == GameSceneKind.UnionRequest
            ? CollectUnionTowers()
            : Array.Empty<UnionTowerState>();

        IReadOnlyList<DisasterSlotState> disasterSlots = Array.Empty<DisasterSlotState>();
        bool disasterPlayingAnim = false;
        if (sceneKind == GameSceneKind.DisasterTop)
        {
            disasterSlots = CollectDisasterSlots(out disasterPlayingAnim);
        }

        return new GameScreenState(
            Scene: sceneKind,
            RawSceneName: rawSceneName,
            IsInputBlocked: isInputBlocked,
            HasGlobalFooter: hasGlobalFooter,
            HasGlobalBackButton: hasGlobalBackButton,
            TopPopup: popupKind,
            TopPopupIsClosing: topPopupIsClosing,
            TopPopupTypeName: popupTypeName,
            TopPopupHasConfirmButton: hasConfirm,
            TopPopupHasCancelButton: hasCancel,
            TopPopupSkipButtonReady: skipReady,
            TopPopupSkipMaxReady: skipMaxReady,
            TopPopupDisasterIsSpecialBoss: disasterIsSpBoss,
            IdleRewardsBox: idleBox,
            HomeGiftCandidates: homeGifts,
            QuestSelectUnionRemaining: questUnionRemaining,
            QuestSelectDisasterRemaining: questDisasterRemaining,
            UnionTowers: unionTowers,
            DisasterSlots: disasterSlots,
            DisasterTopHasPlayingAnimation: disasterPlayingAnim);
    }

    internal static bool IsButtonClickable(AppButton? button)
    {
        if (button == null || button.gameObject == null || !button.gameObject.activeInHierarchy || !button.interactable)
        {
            return false;
        }

        return !button.HasRaycastReceiver || button.RaycastActiveSelf;
    }

    internal static GlobalFooterViewController? FindGlobalFooter(out bool isActive)
    {
        isActive = false;
        var footerGo = GameObject.Find(GlobalFooterPath);
        if (footerGo == null || !footerGo.activeInHierarchy)
        {
            return null;
        }

        var ctrl = footerGo.GetComponent<GlobalFooterViewController>();
        isActive = ctrl != null;
        return ctrl;
    }

    internal static AppButton? FindGlobalBackButton()
    {
        var menuGo = GameObject.Find(GlobalMenuPath);
        if (menuGo == null || !menuGo.activeInHierarchy)
        {
            return null;
        }

        var menuCtrl = menuGo.GetComponent<GlobalMenuViewController>();
        if (menuCtrl == null || menuCtrl._headerViewController == null)
        {
            return null;
        }

        AppButton? backBtn = menuCtrl._headerViewController._backButton;
        return IsButtonClickable(backBtn) ? backBtn : null;
    }

    internal static PopupBase? ResolveTopMostPopup()
    {
        var popupServiceGo = GameObject.Find(PopupServicePath);
        if (popupServiceGo == null || !popupServiceGo.activeInHierarchy)
        {
            return null;
        }

        var serviceComp = popupServiceGo.GetComponent<PopupService>();
        if (serviceComp != null && serviceComp.HasOpenPopup())
        {
            PopupBase? frontPopup = serviceComp.GetFrontMostPopup();
            if (frontPopup != null && frontPopup.gameObject != null && frontPopup.gameObject.activeInHierarchy)
            {
                return frontPopup;
            }
        }

        Transform serviceTransform = popupServiceGo.transform;
        for (int r = serviceTransform.childCount - 1; r >= 0; r--)
        {
            Transform rootChild = serviceTransform.GetChild(r);
            if (rootChild == null || rootChild.gameObject == null || !rootChild.gameObject.activeInHierarchy)
            {
                continue;
            }

            for (int p = rootChild.childCount - 1; p >= 0; p--)
            {
                Transform candidate = rootChild.GetChild(p);
                if (candidate == null || candidate.gameObject == null || !candidate.gameObject.activeInHierarchy)
                {
                    continue;
                }

                var popup = candidate.GetComponent<PopupBase>();
                if (popup != null)
                {
                    return popup;
                }
            }
        }

        return null;
    }

    internal static AppButton? ResolvePopupConfirmButton(PopupBase? popup)
    {
        if (popup == null)
        {
            return null;
        }

        AppButton? direct = popup.GetConfirmButton();
        if (direct != null)
        {
            return direct;
        }

        var buttonGroup = popup.GetComponent<PopupBaseButtonGroup>();
        if (buttonGroup != null && buttonGroup._confirmButton != null && buttonGroup._confirmButton._button != null)
        {
            return buttonGroup._confirmButton._button;
        }

        return FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet3/Button_Confirm")
            ?? FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet2/Button_Confirm");
    }

    internal static AppButton? ResolvePopupCancelButton(PopupBase? popup)
    {
        if (popup == null)
        {
            return null;
        }

        AppButton? direct = popup.GetCancelButton();
        if (direct != null)
        {
            return direct;
        }

        var buttonGroup = popup.GetComponent<PopupBaseButtonGroup>();
        if (buttonGroup != null)
        {
            if (buttonGroup._cancelButton != null && buttonGroup._cancelButton._button != null)
            {
                return buttonGroup._cancelButton._button;
            }

            if (buttonGroup._closeButton != null && buttonGroup._closeButton._button != null)
            {
                return buttonGroup._closeButton._button;
            }
        }

        return FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet3/Button_Cancel")
            ?? FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet2/Button_Cancel")
            ?? FindChildAppButton(popup.transform, "Box/Parent/Button_Close");
    }

    internal static AppButton? FindChildAppButton(Transform? root, string relativePath)
    {
        if (root == null)
        {
            return null;
        }

        Transform? child = root.Find(relativePath);
        return child != null ? child.GetComponent<AppButton>() : null;
    }

    internal static T? FindInScene<T>(string sceneName) where T : Component
    {
        int sceneCount = SceneManager.sceneCount;
        for (int s = 0; s < sceneCount; s++)
        {
            Scene scene = SceneManager.GetSceneAt(s);
            if (!scene.IsValid() || !scene.isLoaded || !string.Equals(scene.name, sceneName, StringComparison.Ordinal))
            {
                continue;
            }

            var roots = scene.GetRootGameObjects();
            if (roots == null)
            {
                continue;
            }

            for (int r = 0; r < roots.Length; r++)
            {
                var rootGo = roots[r];
                if (rootGo == null || !rootGo.activeInHierarchy)
                {
                    continue;
                }

                var comp = rootGo.GetComponentInChildren<T>(includeInactive: false);
                if (comp != null)
                {
                    return comp;
                }
            }
        }

        return null;
    }

    internal static QuestSelectButton? ResolveActiveUnionQuestButton(Project.QuestSelect.Top.SubViewController ctrl)
    {
        if (ctrl == null)
        {
            return null;
        }

        if (ctrl._unionQuestButtonGroup != null && ctrl._unionQuestButtonGroup.gameObject != null)
        {
            Transform groupTransform = ctrl._unionQuestButtonGroup.transform;
            var buttons = groupTransform.GetComponentsInChildren<QuestSelectButton>(includeInactive: false);
            if (buttons != null)
            {
                for (int i = 0; i < buttons.Count; i++)
                {
                    var btn = buttons[i];
                    if (btn != null && btn.gameObject != null && btn.gameObject.activeInHierarchy)
                    {
                        return btn;
                    }
                }
            }
        }

        return ctrl._unionQuestButton;
    }

    internal static bool HasStoryEventBubbleMarker(GameObject root)
    {
        if (root == null)
        {
            return false;
        }

        var texts = root.GetComponentsInChildren<TMP_Text>(includeInactive: false);
        if (texts != null)
        {
            for (int i = 0; i < texts.Count; i++)
            {
                var tmp = texts[i];
                if (tmp == null || tmp.gameObject == null || !tmp.gameObject.activeInHierarchy)
                {
                    continue;
                }

                string? value = tmp.text;
                if (!string.IsNullOrEmpty(value) && value.Contains("EVENT", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        var sprites = root.GetComponentsInChildren<SpriteRenderer>(includeInactive: false);
        if (sprites != null)
        {
            for (int i = 0; i < sprites.Count; i++)
            {
                var sr = sprites[i];
                if (sr == null || sr.gameObject == null || !sr.gameObject.activeInHierarchy || sr.sprite == null)
                {
                    continue;
                }

                string? spriteName = sr.sprite.name;
                if (!string.IsNullOrEmpty(spriteName) &&
                    spriteName.Contains("limited", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static (GameSceneKind Kind, string RawName) DetectScene()
    {
        Scene activeScene = SceneManager.GetActiveScene();
        string rawName = activeScene.IsValid() && !string.IsNullOrEmpty(activeScene.name)
            ? activeScene.name
            : string.Empty;

        string disasterBattleSceneName = DisasterScene.SceneName ?? string.Empty;
        if (string.Equals(rawName, disasterBattleSceneName, StringComparison.Ordinal) ||
            FindDisasterBattleSceneComponent() != null)
        {
            return (GameSceneKind.DisasterBattle, string.IsNullOrEmpty(rawName) ? disasterBattleSceneName : rawName);
        }

        GameSceneKind kind = rawName switch
        {
            "Home" => GameSceneKind.Home,
            "QuestSelect" => GameSceneKind.QuestSelect,
            "UnionRequest" => GameSceneKind.UnionRequest,
            "DisasterTop" => GameSceneKind.DisasterTop,
            "DisasterResult" => GameSceneKind.DisasterResult,
            _ => GameSceneKind.Unknown
        };

        return (kind, rawName);
    }

    private static DisasterScene? FindDisasterBattleSceneComponent()
    {
        int sceneCount = SceneManager.sceneCount;
        for (int s = 0; s < sceneCount; s++)
        {
            Scene scene = SceneManager.GetSceneAt(s);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                continue;
            }

            var roots = scene.GetRootGameObjects();
            if (roots == null)
            {
                continue;
            }

            for (int r = 0; r < roots.Length; r++)
            {
                var rootGo = roots[r];
                if (rootGo == null || !rootGo.activeInHierarchy)
                {
                    continue;
                }

                var ds = rootGo.GetComponent<DisasterScene>();
                if (ds != null)
                {
                    return ds;
                }
            }
        }

        return null;
    }

    private static bool DetectInputBlocked()
    {
        var engineGo = GameObject.Find(EngineRootPath);
        var loading = engineGo != null ? engineGo.GetComponentInChildren<Absf.Loading>(includeInactive: true) : null;
        bool apiLoading = loading != null && (
            (loading._runningElementInfos != null && loading._runningElementInfos.Count > 0) ||
            (loading._loadingDisplay != null && loading._loadingDisplay.activeInHierarchy));
        if (apiLoading)
        {
            return true;
        }

        var systemViewGo = GameObject.Find(SystemViewPath);
        if (systemViewGo == null)
        {
            return false;
        }

        var systemView = systemViewGo.GetComponent<SystemView>();
        if (systemView == null)
        {
            return false;
        }

        bool masked = systemView.RaycastMask != null && systemView.RaycastMask.IsShown;
        bool transitioning = systemView.Transition != null &&
                             systemView.Transition._showingTransitionTypes != null &&
                             systemView.Transition._showingTransitionTypes.Count > 0;

        return masked || transitioning;
    }

    private static IdleRewardsBoxState ReadIdleRewardsBoxState(GlobalFooterViewController? footerCtrl)
    {
        if (footerCtrl == null || footerCtrl._explorationRewardsView == null)
        {
            return IdleRewardsBoxState.Unknown;
        }

        IdleExplorationRewardsServiceView view = footerCtrl._explorationRewardsView;
        if (!view.IsUnlockedExploration())
        {
            return IdleRewardsBoxState.Empty;
        }

        if (view._rewardsEmpty != null && view._rewardsEmpty.activeInHierarchy)
        {
            return IdleRewardsBoxState.Empty;
        }

        bool hasCharge = view._rewardsCharge != null && view._rewardsCharge.activeInHierarchy;
        bool hasMax = view._rewardsMax != null && view._rewardsMax.activeInHierarchy;
        if ((hasCharge || hasMax) && IsButtonClickable(view._rewardsBoxButton))
        {
            return IdleRewardsBoxState.Claimable;
        }

        return IdleRewardsBoxState.Unknown;
    }

    private static (
        TopPopupKind Kind,
        string? TypeName,
        bool HasConfirm,
        bool HasCancel,
        bool SkipReady,
        bool SkipMaxReady,
        bool DisasterIsSpBoss) InspectTopPopup(PopupBase? popup)
    {
        if (popup == null)
        {
            return (TopPopupKind.None, null, false, false, false, false, false);
        }

        string? typeName = popup.GetIl2CppType()?.FullName;
        bool hasConfirm = IsButtonClickable(ResolvePopupConfirmButton(popup));
        bool hasCancel = IsButtonClickable(ResolvePopupCancelButton(popup));

        if (popup.TryCast<SimpleRewardPopup>() != null)
        {
            return (TopPopupKind.SimpleReward, typeName, hasConfirm, hasCancel, false, false, false);
        }

        if (popup.TryCast<RewardPopup>() != null)
        {
            return (TopPopupKind.IdleReward, typeName, hasConfirm, hasCancel, false, false, false);
        }

        if (popup.TryCast<QuestClearRewardNotifyPopup>() != null)
        {
            return (TopPopupKind.ClearReward, typeName, hasConfirm, hasCancel, false, false, false);
        }

        if (popup.TryCast<SkipRewardPopup>() != null)
        {
            return (TopPopupKind.SkipReward, typeName, hasConfirm, hasCancel, false, false, false);
        }

        var unionDetail = popup.TryCast<UnionRequestDetailPopup>();
        if (unionDetail != null)
        {
            bool skipReady = IsButtonClickable(unionDetail._skipButton);
            return (TopPopupKind.UnionRequestDetail, typeName, hasConfirm, hasCancel, skipReady, false, false);
        }

        var unionSkipConfirm = popup.TryCast<UnionRequestSkipConfirmPopup>();
        if (unionSkipConfirm != null)
        {
            bool maxReady = IsSkipMaxNeededAndClickable(unionSkipConfirm._countSelectView);
            return (TopPopupKind.UnionRequestSkipConfirm, typeName, hasConfirm, hasCancel, false, maxReady, false);
        }

        var disasterDetail = popup.TryCast<DisasterQuestDetailPopup>();
        if (disasterDetail != null)
        {
            bool skipReady = IsButtonClickable(disasterDetail._skipButton);
            bool isSpBoss = disasterDetail._disasterSpBossBadgeToggle != null &&
                            disasterDetail._disasterSpBossBadgeToggle.ToggleValue;
            return (TopPopupKind.DisasterDetail, typeName, hasConfirm, hasCancel, skipReady, false, isSpBoss);
        }

        if (popup.TryCast<SimpleSkipConfirmPopup>() != null)
        {
            return (TopPopupKind.SimpleSkipConfirm, typeName, hasConfirm, hasCancel, false, false, false);
        }

        if (popup.TryCast<ConfirmNoteButtonTwoPopup>() != null)
        {
            return (TopPopupKind.ConfirmNoteButton2, typeName, hasConfirm, hasCancel, false, false, false);
        }

        return (TopPopupKind.Unknown, typeName, hasConfirm, hasCancel, false, false, false);
    }

    private static bool IsSkipMaxNeededAndClickable(CountSelectView? countSelectView)
    {
        if (countSelectView == null || !IsButtonClickable(countSelectView._maxButton))
        {
            return false;
        }

        if (countSelectView._maxCount <= 1)
        {
            return false;
        }

        if (countSelectView._sliderView != null)
        {
            return countSelectView._sliderView.Value < countSelectView._maxCount;
        }

        if (countSelectView._currentSkipCountText != null &&
            int.TryParse(countSelectView._currentSkipCountText.text?.Trim(), out int currentCount))
        {
            return currentCount < countSelectView._maxCount;
        }

        return false;
    }

    private static IReadOnlyList<HomeGiftCandidate> CollectHomeGiftCandidates()
    {
        var controller = FindInScene<HomeCharacterController>("Home");
        if (controller != null && !controller._canTapCharacter)
        {
            return Array.Empty<HomeGiftCandidate>();
        }

        var candidates = new List<HomeGiftCandidate>();
        int sceneCount = SceneManager.sceneCount;

        for (int s = 0; s < sceneCount; s++)
        {
            Scene scene = SceneManager.GetSceneAt(s);
            if (!scene.IsValid() || !scene.isLoaded || !string.Equals(scene.name, "Home", StringComparison.Ordinal))
            {
                continue;
            }

            var roots = scene.GetRootGameObjects();
            if (roots == null)
            {
                continue;
            }

            for (int r = 0; r < roots.Length; r++)
            {
                var rootGo = roots[r];
                if (rootGo == null || !rootGo.activeInHierarchy)
                {
                    continue;
                }

                var roamers = rootGo.GetComponentsInChildren<HomeCharacterViewController>(includeInactive: false);
                if (roamers != null)
                {
                    for (int i = 0; i < roamers.Count; i++)
                    {
                        var ch = roamers[i];
                        if (ch == null || ch.gameObject == null || !ch.gameObject.activeInHierarchy || !ch._canOpenEventPopup)
                        {
                            continue;
                        }

                        HomeCharacterModel? model = ch.Model;
                        if (model == null)
                        {
                            continue;
                        }

                        candidates.Add(new HomeGiftCandidate(
                            CharacterId: model.MCharacterId,
                            VisitorId: model.MVisitorId,
                            IsFixedCharacter: false,
                            EventTypeCode: (int)model.HomeEventType,
                            HasEvent: model.HasEvent,
                            HasStoryEventBubble: HasStoryEventBubbleMarker(ch.gameObject)));
                    }
                }

                var fixedCharas = rootGo.GetComponentsInChildren<HomeFixedCharacterViewController>(includeInactive: false);
                if (fixedCharas != null)
                {
                    for (int i = 0; i < fixedCharas.Count; i++)
                    {
                        var fc = fixedCharas[i];
                        if (fc == null || fc.gameObject == null || !fc.gameObject.activeInHierarchy || !fc._canOpenEventPopup)
                        {
                            continue;
                        }

                        HomeFixedCharacterModel? model = fc.Model;
                        if (model == null)
                        {
                            continue;
                        }

                        candidates.Add(new HomeGiftCandidate(
                            CharacterId: model.MCharacterId,
                            VisitorId: model.MVisitorId,
                            IsFixedCharacter: true,
                            EventTypeCode: (int)model.HomeEventType,
                            HasEvent: model.HasEvent,
                            HasStoryEventBubble: HasStoryEventBubbleMarker(fc.gameObject)));
                    }
                }
            }
        }

        return candidates;
    }

    private static void ReadQuestSelectCounts(out int? unionRemaining, out int? disasterRemaining)
    {
        unionRemaining = null;
        disasterRemaining = null;

        var ctrl = FindInScene<Project.QuestSelect.Top.SubViewController>("QuestSelect");
        if (ctrl == null)
        {
            return;
        }

        QuestSelectButton? unionBtn = ResolveActiveUnionQuestButton(ctrl);
        if (unionBtn != null && unionBtn._valueText != null &&
            AutomationParsers.TryParseFraction(unionBtn._valueText.text, out int unionCur, out _))
        {
            unionRemaining = unionCur;
        }

        if (ctrl._disasterButton != null && ctrl._disasterButton._valueText != null &&
            AutomationParsers.TryParseFraction(ctrl._disasterButton._valueText.text, out int disasterCur, out _))
        {
            disasterRemaining = disasterCur;
        }
    }

    private static IReadOnlyList<UnionTowerState> CollectUnionTowers()
    {
        var ctrl = FindInScene<Project.UnionRequest.Top.SubViewController>("UnionRequest");
        if (ctrl == null || ctrl._unionContentViews == null || ctrl._model == null)
        {
            return Array.Empty<UnionTowerState>();
        }

        var towers = new List<UnionTowerState>();
        var views = ctrl._unionContentViews;
        for (int i = 0; i < views.Length; i++)
        {
            var view = views[i];
            if (view == null || view.gameObject == null || !view.gameObject.activeInHierarchy)
            {
                continue;
            }

            bool buttonClickable = IsButtonClickable(view._challengeButton);
            IUnionRequestContentViewModel? model = view._model;
            if (model != null)
            {
                bool openObjActive = view._openRootObject == null || view._openRootObject.activeInHierarchy;
                bool isOpen = model.IsOpeningStage && openObjActive;
                bool entryReady = (model.CanChallenge || model.CanSkip) && buttonClickable;
                towers.Add(new UnionTowerState(
                    Index: i,
                    UnionKey: model.UnionType.ToString(),
                    IsOpen: isOpen,
                    RemainingCount: model.ChallengeRemainingCount,
                    MaxCount: model.ChallengeMaxCount,
                    CanChallenge: model.CanChallenge,
                    CanSkip: model.CanSkip,
                    IsEntryButtonClickable: entryReady));
                continue;
            }

            bool fallbackOpen = view._openRootObject != null && view._openRootObject.activeInHierarchy;
            int rem = 0;
            int max = 0;
            if (view._challengeCountText != null)
            {
                AutomationParsers.TryParseFraction(view._challengeCountText.text, out rem, out max);
            }

            towers.Add(new UnionTowerState(
                Index: i,
                UnionKey: view._unionType.ToString(),
                IsOpen: fallbackOpen,
                RemainingCount: rem,
                MaxCount: max,
                CanChallenge: buttonClickable,
                CanSkip: true,
                IsEntryButtonClickable: buttonClickable));
        }

        return towers;
    }

    private static IReadOnlyList<DisasterSlotState> CollectDisasterSlots(out bool isPlayingInAnimations)
    {
        isPlayingInAnimations = false;
        var ctrl = FindInScene<Project.Disaster.Top.SubViewController>("DisasterTop");
        if (ctrl == null)
        {
            return Array.Empty<DisasterSlotState>();
        }

        isPlayingInAnimations = ctrl._isPlayingDisasterInAnimations;

        var thumbs = ctrl._disasterThumbnails;
        var slotModels = ctrl._disasterInfoModel?.SlotModels;
        if (thumbs == null || slotModels == null)
        {
            return Array.Empty<DisasterSlotState>();
        }

        int count = Math.Min(thumbs.Length, slotModels.Length);
        var slots = new List<DisasterSlotState>(count);

        for (int i = 0; i < count; i++)
        {
            DisasterThumbnail? thumb = thumbs[i];
            DisasterSlotModel? model = slotModels[i];
            if (thumb == null || model == null)
            {
                continue;
            }

            bool isNormalArea = thumb.transform != null &&
                                thumb.transform.parent != null &&
                                thumb.transform.parent.parent != null &&
                                string.Equals(thumb.transform.parent.parent.name, "DisasterArea", StringComparison.Ordinal);

            Transform? waitingNode = thumb.transform?.Find("RootUI/Anim/Waiting");
            Transform? noneNode = thumb.transform?.Find("RootUI/Anim/None");
            bool waitingActive = waitingNode != null && waitingNode.gameObject != null && waitingNode.gameObject.activeInHierarchy;
            bool noneActive = noneNode != null && noneNode.gameObject != null && noneNode.gameObject.activeInHierarchy;

            bool uiActive = isNormalArea &&
                            thumb.gameObject != null &&
                            thumb.gameObject.activeInHierarchy &&
                            waitingActive &&
                            !noneActive &&
                            IsButtonClickable(thumb._mainButton);

            bool specialLvActive = thumb._specialLvTextRoot != null && thumb._specialLvTextRoot.activeInHierarchy;

            slots.Add(new DisasterSlotState(
                SlotIndex: i,
                IsDisasterSet: model.IsDisasterSet,
                IsSpecialBoss: model.IsSpecialBoss,
                IsNormalAreaUiActive: uiActive,
                IsSpecialLvBadgeActive: specialLvActive));
        }

        return slots;
    }
}

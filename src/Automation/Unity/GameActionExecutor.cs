using System;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using Project;
using Project.Disaster;
using Project.Disaster.Top;
using Project.Home;
using Project.Home.AI;
using Project.Outgame;
using Project.UnionRequest;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace IfYouGazeLongIntoAbyss3.Automation.Unity;

public static class GameActionExecutor
{
    public static bool Execute(AutomationAction action)
    {
        try
        {
            return action.Kind switch
            {
                AutomationActionKind.None => true,
                AutomationActionKind.ClickFooterHome => ClickFooterHome(),
                AutomationActionKind.ClickFooterQuestSelect => ClickFooterQuestSelect(),
                AutomationActionKind.ClickHeaderBack => ClickHeaderBack(),
                AutomationActionKind.ClickIdleRewardsBox => ClickIdleRewardsBox(),
                AutomationActionKind.TriggerHomeGift => TriggerHomeGift(action),
                AutomationActionKind.ClickQuestSelectUnionRequest => ClickQuestSelectUnionRequest(),
                AutomationActionKind.ClickQuestSelectDisaster => ClickQuestSelectDisaster(),
                AutomationActionKind.ClickUnionTowerChallenge => ClickUnionTowerChallenge(action.TargetIndex),
                AutomationActionKind.ClickDisasterSlot => ClickDisasterSlot(action.TargetIndex),
                AutomationActionKind.ClickTopPopupClose => ClickTopPopupClose(),
                AutomationActionKind.ClickTopPopupConfirm => ClickTopPopupConfirm(),
                AutomationActionKind.ClickTopPopupCancel => ClickTopPopupCancel(),
                AutomationActionKind.ClickTopPopupSkip => ClickTopPopupSkip(),
                AutomationActionKind.ClickTopPopupSkipMax => ClickTopPopupSkipMax(),
                AutomationActionKind.ClickDisasterResultNext => ClickDisasterResultNext(),
                _ => false
            };
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[Automation] Action {action.Kind} failed: {ex}");
            return false;
        }
    }

    private static bool ClickFooterHome()
    {
        var footer = GameStateObserver.FindGlobalFooter(out bool isActive);
        if (!isActive || footer == null || footer._homeButton == null)
        {
            return false;
        }

        return TryClickAppButton(footer._homeButton.Button, "Footer.Home");
    }

    private static bool ClickFooterQuestSelect()
    {
        var footer = GameStateObserver.FindGlobalFooter(out bool isActive);
        if (!isActive || footer == null || footer._questButton == null)
        {
            return false;
        }

        return TryClickAppButton(footer._questButton.Button, "Footer.QuestSelect");
    }

    private static bool ClickHeaderBack()
    {
        AppButton? backBtn = GameStateObserver.FindGlobalBackButton();
        return TryClickAppButton(backBtn, "Header.Back");
    }

    private static bool ClickIdleRewardsBox()
    {
        var footer = GameStateObserver.FindGlobalFooter(out bool isActive);
        if (!isActive || footer == null || footer._explorationRewardsView == null)
        {
            return false;
        }

        return TryClickAppButton(footer._explorationRewardsView._rewardsBoxButton, "Footer.RewardsBox");
    }

    private static bool TriggerHomeGift(AutomationAction action)
    {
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

                if (!action.TargetIsFixedCharacter)
                {
                    var roamers = rootGo.GetComponentsInChildren<HomeCharacterViewController>(includeInactive: false);
                    if (roamers == null)
                    {
                        continue;
                    }

                    for (int i = 0; i < roamers.Count; i++)
                    {
                        var ch = roamers[i];
                        if (ch == null || ch.gameObject == null || !ch.gameObject.activeInHierarchy || !ch._canOpenEventPopup)
                        {
                            continue;
                        }

                        HomeCharacterModel? model = ch.Model;
                        if (model == null ||
                            model.MCharacterId != action.TargetCharacterId ||
                            model.MVisitorId != action.TargetVisitorId ||
                            !model.HasEvent ||
                            GameStateObserver.HasStoryEventBubbleMarker(ch.gameObject))
                        {
                            continue;
                        }

                        if ((int)model.HomeEventType == 2)
                        {
                            Plugin.Log.LogInfo($"[Automation] Triggering HomeCharacter DailyNormal (CharaId={model.MCharacterId})");
                            ch.OpenDailyNormalEventPopup();
                            return true;
                        }

                        if ((int)model.HomeEventType == 3)
                        {
                            Plugin.Log.LogInfo($"[Automation] Triggering HomeCharacter DailyLove (CharaId={model.MCharacterId})");
                            ch.OpenDailyLoveEventPopup();
                            return true;
                        }
                    }
                }
                else
                {
                    var fixedCharas = rootGo.GetComponentsInChildren<HomeFixedCharacterViewController>(includeInactive: false);
                    if (fixedCharas == null)
                    {
                        continue;
                    }

                    for (int i = 0; i < fixedCharas.Count; i++)
                    {
                        var fc = fixedCharas[i];
                        if (fc == null || fc.gameObject == null || !fc.gameObject.activeInHierarchy || !fc._canOpenEventPopup)
                        {
                            continue;
                        }

                        HomeFixedCharacterModel? model = fc.Model;
                        if (model == null ||
                            model.MCharacterId != action.TargetCharacterId ||
                            model.MVisitorId != action.TargetVisitorId ||
                            !model.HasEvent ||
                            GameStateObserver.HasStoryEventBubbleMarker(fc.gameObject))
                        {
                            continue;
                        }

                        int eventType = (int)model.HomeEventType;
                        if (eventType == 2 || eventType == 3)
                        {
                            Plugin.Log.LogInfo($"[Automation] Triggering HomeFixedCharacter {model.HomeEventType} (CharaId={model.MCharacterId}, VisitorId={model.MVisitorId})");
                            fc.OpenDailyEventPopup(model);
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    private static bool ClickQuestSelectUnionRequest()
    {
        var ctrl = GameStateObserver.FindInScene<Project.QuestSelect.Top.SubViewController>("QuestSelect");
        var btn = ctrl != null ? GameStateObserver.ResolveActiveUnionQuestButton(ctrl) : null;
        AppButton? appBtn = btn != null && btn._lockableButton != null ? btn._lockableButton._normalButton : null;
        return TryClickAppButton(appBtn, "QuestSelect.UnionRequest");
    }

    private static bool ClickQuestSelectDisaster()
    {
        var ctrl = GameStateObserver.FindInScene<Project.QuestSelect.Top.SubViewController>("QuestSelect");
        AppButton? appBtn = ctrl != null && ctrl._disasterButton != null && ctrl._disasterButton._lockableButton != null
            ? ctrl._disasterButton._lockableButton._normalButton
            : null;
        return TryClickAppButton(appBtn, "QuestSelect.Disaster");
    }

    private static bool ClickUnionTowerChallenge(int index)
    {
        var ctrl = GameStateObserver.FindInScene<Project.UnionRequest.Top.SubViewController>("UnionRequest");
        if (ctrl == null || ctrl._unionContentViews == null || index < 0 || index >= ctrl._unionContentViews.Length)
        {
            return false;
        }

        UnionRequestContentView? view = ctrl._unionContentViews[index];
        return view != null && TryClickAppButton(view._challengeButton, $"UnionRequest.Challenge[{index}]");
    }

    private static bool ClickDisasterSlot(int index)
    {
        var ctrl = GameStateObserver.FindInScene<Project.Disaster.Top.SubViewController>("DisasterTop");
        if (ctrl == null || ctrl._disasterThumbnails == null || ctrl._disasterInfoModel?.SlotModels == null)
        {
            return false;
        }

        if (index < 0 || index >= ctrl._disasterThumbnails.Length || index >= ctrl._disasterInfoModel.SlotModels.Length)
        {
            return false;
        }

        DisasterSlotModel? slotModel = ctrl._disasterInfoModel.SlotModels[index];
        DisasterThumbnail? thumb = ctrl._disasterThumbnails[index];
        if (slotModel == null || thumb == null)
        {
            return false;
        }

        // Re-verify Special Boss safety guard immediately prior to click.
        if (!slotModel.IsDisasterSet ||
            slotModel.IsSpecialBoss ||
            (thumb._specialLvTextRoot != null && thumb._specialLvTextRoot.activeInHierarchy))
        {
            Plugin.Log.LogWarning($"[Automation] Refused to click Disaster slot #{index} because SpecialBoss guard triggered.");
            return false;
        }

        return TryClickAppButton(thumb._mainButton, $"DisasterTop.Slot[{index}]");
    }

    private static bool ClickTopPopupClose()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        if (popup == null)
        {
            return false;
        }

        var rewardPopup = popup.TryCast<RewardPopup>();
        if (rewardPopup != null)
        {
            return TryClickAppButton(rewardPopup._button, "RewardPopup.FullScreenButton");
        }

        var skipRewardPopup = popup.TryCast<SkipRewardPopup>();
        if (skipRewardPopup != null)
        {
            return TryClickAppButton(skipRewardPopup._button, "SkipRewardPopup.FullScreenButton");
        }

        var closeAppBtn = GameStateObserver.FindChildAppButton(popup.transform, "Box/Parent/FullScreenCloseButton");
        if (TryClickAppButton(closeAppBtn, "Popup.FullScreenCloseButton"))
        {
            return true;
        }

        var buttonGroup = popup.GetComponent<PopupBaseButtonGroup>();
        if (buttonGroup != null)
        {
            if (buttonGroup._closeButton != null && TryClickAppButton(buttonGroup._closeButton._button, "Popup.CloseButton"))
            {
                return true;
            }

            if (buttonGroup._outerAreaButton != null && TryClickAppButton(buttonGroup._outerAreaButton._button, "Popup.OuterAreaButton"))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ClickTopPopupConfirm()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        AppButton? confirmBtn = GameStateObserver.ResolvePopupConfirmButton(popup);
        return TryClickAppButton(confirmBtn, "Popup.Confirm");
    }

    private static bool ClickTopPopupCancel()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        AppButton? cancelBtn = GameStateObserver.ResolvePopupCancelButton(popup);
        return TryClickAppButton(cancelBtn, "Popup.Cancel");
    }

    private static bool ClickTopPopupSkip()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        if (popup == null)
        {
            return false;
        }

        var unionDetail = popup.TryCast<UnionRequestDetailPopup>();
        if (unionDetail != null)
        {
            return TryClickAppButton(unionDetail._skipButton, "UnionRequestDetailPopup.Skip");
        }

        var disasterDetail = popup.TryCast<DisasterQuestDetailPopup>();
        if (disasterDetail != null)
        {
            if (disasterDetail._disasterSpBossBadgeToggle != null && disasterDetail._disasterSpBossBadgeToggle.ToggleValue)
            {
                Plugin.Log.LogWarning("[Automation] Refused to click Skip on SpecialBoss DisasterQuestDetailPopup.");
                return false;
            }

            return TryClickAppButton(disasterDetail._skipButton, "DisasterQuestDetailPopup.Skip");
        }

        return false;
    }

    private static bool ClickTopPopupSkipMax()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        var skipConfirm = popup != null ? popup.TryCast<UnionRequestSkipConfirmPopup>() : null;
        if (skipConfirm == null || skipConfirm._countSelectView == null)
        {
            return false;
        }

        return TryClickAppButton(skipConfirm._countSelectView._maxButton, "UnionRequestSkipConfirmPopup.Max");
    }

    private static bool ClickDisasterResultNext()
    {
        var nextGo = GameObject.Find(GameStateObserver.DisasterResultNextButtonPath);
        AppButton? nextBtn = nextGo != null ? nextGo.GetComponent<AppButton>() : null;
        return TryClickAppButton(nextBtn, "DisasterResult.Next");
    }

    private static bool TryClickAppButton(AppButton? button, string label)
    {
        if (!GameStateObserver.IsButtonClickable(button))
        {
            return false;
        }

        var eventSystem = EventSystem.current;
        if (eventSystem == null || button == null || button.gameObject == null)
        {
            return false;
        }

        GameObject target = button.gameObject;
        Vector2 screenPos = Vector2.zero;
        var rectTransform = target.GetComponent<RectTransform>();
        if (rectTransform != null)
        {
            var canvas = target.GetComponentInParent<Canvas>();
            Camera? cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;
            screenPos = RectTransformUtility.WorldToScreenPoint(cam, rectTransform.position);
        }

        var pointerData = new PointerEventData(eventSystem)
        {
            button = PointerEventData.InputButton.Left,
            position = screenPos,
            pressPosition = screenPos,
            clickCount = 1
        };

        ExecuteEvents.Execute(target, pointerData, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(target, pointerData, ExecuteEvents.pointerUpHandler);
        ExecuteEvents.Execute(target, pointerData, ExecuteEvents.pointerClickHandler);

        Plugin.Log.LogInfo($"[Automation] Clicked {label} ({target.name})");
        return true;
    }
}

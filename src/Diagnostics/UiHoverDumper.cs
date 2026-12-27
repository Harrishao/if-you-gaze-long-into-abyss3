using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using Project;
using Project.Disaster.Top;
using Project.Home;
using Project.Home.AI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace IfYouGazeLongIntoAbyss3.Diagnostics;

public static class UiHoverDumper
{
    private const int MaxRaycastHits = 8;
    private const int MaxWorldHits = 8;
    private const float MaxWorldRayDistance = 1000f;
    private const int MaxSubtreeDepth = 5;
    private const int MaxSubtreeNodes = 60;
    private const int MaxPopupScanNodes = 400;
    private const int MaxPopupVisibleTexts = 15;
    private const int MaxPopupButtons = 16;

    private readonly record struct InspectedNode(
        IReadOnlyList<string> Components,
        string? TextSummary,
        bool? ButtonInteractable,
        bool? ButtonRaycastActive,
        string? ExtraInfo);

    public static (bool Success, string ToastMessage) CaptureAndDump()
    {
        try
        {
            var eventSystem = EventSystem.current;
            if (eventSystem == null)
            {
                Plugin.Log.LogWarning("[UiHoverDumper] EventSystem.current is null.");
                return (false, "UI Dump失败: EventSystem未就绪");
            }

            Vector3 mousePos = Input.mousePosition;
            var pointerData = new PointerEventData(eventSystem)
            {
                position = new Vector2(mousePos.x, mousePos.y)
            };

            var rawResults = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
            eventSystem.RaycastAll(pointerData, rawResults);

            var hits = new List<UiRaycastHitInfo>();
            GameObject? primaryHitObject = null;

            for (int i = 0; i < rawResults.Count && hits.Count < MaxRaycastHits; i++)
            {
                var result = rawResults[i];
                var go = result.gameObject;
                if (go == null)
                {
                    continue;
                }

                if (primaryHitObject == null)
                {
                    primaryHitObject = go;
                }

                var inspected = InspectGameObject(go);
                hits.Add(new UiRaycastHitInfo(
                    Index: hits.Count,
                    FullPath: GetGameObjectPath(go.transform),
                    IsActiveInHierarchy: go.activeInHierarchy,
                    Depth: result.depth,
                    SortingLayer: result.sortingLayer,
                    SortingOrder: result.sortingOrder,
                    Components: inspected.Components,
                    TextSummary: inspected.TextSummary,
                    ButtonInteractable: inspected.ButtonInteractable,
                    ButtonRaycastActive: inspected.ButtonRaycastActive,
                    ExtraInfo: inspected.ExtraInfo));
            }

            var worldHits = CollectWorldHits(mousePos, out GameObject? primaryWorldHitObject);
            if (primaryHitObject == null && primaryWorldHitObject != null)
            {
                primaryHitObject = primaryWorldHitObject;
            }

            var ancestorChain = new List<UiAncestorCandidate>();
            var ancestorTransforms = new List<Transform>();
            string? containerPath = null;
            var containerSubtree = new List<UiChildNodeSummary>();

            if (primaryHitObject != null)
            {
                Transform? current = primaryHitObject.transform;
                while (current != null)
                {
                    var currentGo = current.gameObject;
                    if (currentGo == null)
                    {
                        break;
                    }

                    var inspected = InspectGameObject(currentGo);
                    ancestorChain.Add(new UiAncestorCandidate(
                        Name: currentGo.name,
                        FullPath: GetGameObjectPath(current),
                        Components: inspected.Components,
                        TextSummary: inspected.TextSummary,
                        ButtonInteractable: inspected.ButtonInteractable,
                        ButtonRaycastActive: inspected.ButtonRaycastActive,
                        ExtraInfo: inspected.ExtraInfo));
                    ancestorTransforms.Add(current);
                    current = current.parent;
                }

                int containerIdx = UiDumpFormatter.SelectInteractiveContainerIndex(ancestorChain);
                if (containerIdx >= 0 && containerIdx < ancestorTransforms.Count)
                {
                    Transform containerTransform = ancestorTransforms[containerIdx];
                    containerPath = ancestorChain[containerIdx].FullPath;
                    CollectSubtree(containerTransform, containerTransform, initialDepth: 0, containerSubtree);
                }
            }

            UiPopupSummary? topPopup = CollectTopPopupSummary();

            var snapshot = new UiDumpSnapshot(
                Timestamp: DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                ScreenWidth: Screen.width,
                ScreenHeight: Screen.height,
                MouseX: mousePos.x,
                MouseY: mousePos.y,
                ActiveScenes: DetectActiveScenes(),
                ActivePages: DetectActivePages(),
                RaycastHits: hits,
                AncestorChain: ancestorChain,
                ContainerPath: containerPath,
                ContainerSubtree: containerSubtree,
                WorldHits: worldHits,
                TopPopup: topPopup);

            string report = UiDumpFormatter.FormatReport(snapshot);

            Plugin.Log.LogInfo("\n" + report);

            string logDir = Path.Combine(Paths.PluginPath, MyPluginInfo.PLUGIN_NAME);
            Directory.CreateDirectory(logDir);
            string dumpLogPath = Path.Combine(logDir, "ui-dumps.log");
            File.AppendAllText(dumpLogPath, report + Environment.NewLine + Environment.NewLine, Encoding.UTF8);

            GUIUtility.systemCopyBuffer = report;

            string toast = worldHits.Count > 0
                ? $"已Dump UI({hits.Count}) / World({worldHits.Count}) -> 日志&剪贴板"
                : $"已Dump UI ({hits.Count}命中) -> 日志&剪贴板";
            return (true, toast);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[UiHoverDumper] Failed to dump UI: {ex}");
            return (false, "UI Dump失败，请查看日志");
        }
    }

    private static List<UiWorldHitInfo> CollectWorldHits(Vector3 mousePos, out GameObject? primaryWorldHitObject)
    {
        primaryWorldHitObject = null;
        var worldHits = new List<UiWorldHitInfo>();
        var seenObjectIds = new HashSet<int>();

        var rawCameras = Camera.allCameras;
        if (rawCameras == null || rawCameras.Length == 0)
        {
            return worldHits;
        }

        var activeCameras = new List<Camera>();
        Vector2 screenPoint = new Vector2(mousePos.x, mousePos.y);
        for (int i = 0; i < rawCameras.Length; i++)
        {
            var cam = rawCameras[i];
            if (cam != null &&
                cam.enabled &&
                cam.gameObject != null &&
                cam.gameObject.activeInHierarchy &&
                cam.targetTexture == null &&
                cam.cullingMask != 0 &&
                cam.pixelRect.Contains(screenPoint))
            {
                activeCameras.Add(cam);
            }
        }

        activeCameras.Sort((a, b) => b.depth.CompareTo(a.depth));

        for (int c = 0; c < activeCameras.Count && worldHits.Count < MaxWorldHits; c++)
        {
            var cam = activeCameras[c];
            string camName = cam.gameObject.name;
            int cullingMask = cam.cullingMask;
            Ray ray = cam.ScreenPointToRay(mousePos);

            if (cam.GetComponent<HomeCamera>() != null)
            {
                CollectHomeCharacterTapHits(cam, camName, ray, seenObjectIds, worldHits, ref primaryWorldHitObject);
            }

            if (worldHits.Count < MaxWorldHits)
            {
                var hits3D = Physics.RaycastAll(ray, MaxWorldRayDistance, cullingMask, QueryTriggerInteraction.Collide);
                if (hits3D != null && hits3D.Length > 0)
                {
                    var sorted3D = new List<(GameObject Target, float Distance)>();
                    for (int h = 0; h < hits3D.Length; h++)
                    {
                        var hit = hits3D[h];
                        var collider = hit.collider;
                        if (collider != null && collider.gameObject != null)
                        {
                            sorted3D.Add((collider.gameObject, hit.distance));
                        }
                    }

                    sorted3D.Sort((a, b) => a.Distance.CompareTo(b.Distance));
                    for (int h = 0; h < sorted3D.Count && worldHits.Count < MaxWorldHits; h++)
                    {
                        AddWorldHit(sorted3D[h].Target, "Physics3D", camName, sorted3D[h].Distance, seenObjectIds, worldHits, ref primaryWorldHitObject);
                    }
                }
            }

            if (worldHits.Count < MaxWorldHits)
            {
                var hits2D = Physics2D.GetRayIntersectionAll(ray, MaxWorldRayDistance, cullingMask);
                if (hits2D != null && hits2D.Length > 0)
                {
                    var sorted2D = new List<(GameObject Target, float Distance)>();
                    for (int h = 0; h < hits2D.Length; h++)
                    {
                        var hit = hits2D[h];
                        var collider = hit.collider;
                        if (collider != null && collider.gameObject != null)
                        {
                            sorted2D.Add((collider.gameObject, hit.distance));
                        }
                    }

                    sorted2D.Sort((a, b) => a.Distance.CompareTo(b.Distance));
                    for (int h = 0; h < sorted2D.Count && worldHits.Count < MaxWorldHits; h++)
                    {
                        AddWorldHit(sorted2D[h].Target, "Physics2D", camName, sorted2D[h].Distance, seenObjectIds, worldHits, ref primaryWorldHitObject);
                    }
                }
            }
        }

        return worldHits;
    }

    private static void CollectHomeCharacterTapHits(
        Camera cam,
        string camName,
        Ray ray,
        HashSet<int> seenObjectIds,
        List<UiWorldHitInfo> worldHits,
        ref GameObject? primaryWorldHitObject)
    {
        int sceneCount = SceneManager.sceneCount;
        Vector3 camPos = cam.transform.position;
        var tappedCandidates = new List<(GameObject Target, string HitKind, float Distance)>();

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
                        if (ch != null && ch.gameObject != null && ch.IsTap(ray))
                        {
                            float dist = Vector3.Distance(camPos, ch.transform.position);
                            tappedCandidates.Add((ch.gameObject, "HomeCharaTap", dist));
                        }
                    }
                }

                var fixedCharas = rootGo.GetComponentsInChildren<HomeFixedCharacterViewController>(includeInactive: false);
                if (fixedCharas != null)
                {
                    for (int i = 0; i < fixedCharas.Count; i++)
                    {
                        var ch = fixedCharas[i];
                        if (ch != null && ch.gameObject != null && ch.IsTap(ray))
                        {
                            float dist = Vector3.Distance(camPos, ch.transform.position);
                            tappedCandidates.Add((ch.gameObject, "HomeFixedCharaTap", dist));
                        }
                    }
                }
            }
        }

        tappedCandidates.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        for (int i = 0; i < tappedCandidates.Count && worldHits.Count < MaxWorldHits; i++)
        {
            var item = tappedCandidates[i];
            AddWorldHit(item.Target, item.HitKind, camName, item.Distance, seenObjectIds, worldHits, ref primaryWorldHitObject);
        }
    }

    private static void AddWorldHit(
        GameObject targetGo,
        string hitKind,
        string camName,
        float distance,
        HashSet<int> seenObjectIds,
        List<UiWorldHitInfo> worldHits,
        ref GameObject? primaryWorldHitObject)
    {
        if (targetGo == null || worldHits.Count >= MaxWorldHits)
        {
            return;
        }

        if (!seenObjectIds.Add(targetGo.GetInstanceID()))
        {
            return;
        }

        if (primaryWorldHitObject == null)
        {
            primaryWorldHitObject = targetGo;
        }

        var inspected = InspectGameObject(targetGo);
        worldHits.Add(new UiWorldHitInfo(
            Index: worldHits.Count,
            HitKind: hitKind,
            CameraName: camName,
            Distance: distance,
            FullPath: GetGameObjectPath(targetGo.transform),
            IsActiveInHierarchy: targetGo.activeInHierarchy,
            Components: inspected.Components,
            TextSummary: inspected.TextSummary,
            ButtonInteractable: inspected.ButtonInteractable,
            ButtonRaycastActive: inspected.ButtonRaycastActive,
            ExtraInfo: inspected.ExtraInfo));
    }

    private static UiPopupSummary? CollectTopPopupSummary()
    {
        var popupService = GameObject.Find("Engine/View/Canvas/Front/PopupService");
        if (popupService == null || !popupService.activeInHierarchy)
        {
            return null;
        }

        Transform? topPopupTransform = null;
        var serviceComp = popupService.GetComponent<PopupService>();
        if (serviceComp != null && serviceComp.HasOpenPopup())
        {
            PopupBase? frontPopup = serviceComp.GetFrontMostPopup();
            if (frontPopup != null && frontPopup.gameObject != null && frontPopup.gameObject.activeInHierarchy)
            {
                topPopupTransform = frontPopup.transform;
            }
        }

        Transform serviceTransform = popupService.transform;

        for (int r = serviceTransform.childCount - 1; r >= 0 && topPopupTransform == null; r--)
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

                if (candidate.GetComponent<PopupBase>() != null)
                {
                    topPopupTransform = candidate;
                    break;
                }
            }
        }

        if (topPopupTransform == null)
        {
            return null;
        }

        var rootInspected = InspectGameObject(topPopupTransform.gameObject);
        var rawTexts = new List<UiPopupTextEntry>();
        var buttons = new List<UiPopupButtonSummary>();

        var queue = new Queue<Transform>();
        queue.Enqueue(topPopupTransform);
        int scannedNodes = 0;

        while (queue.Count > 0 && scannedNodes < MaxPopupScanNodes)
        {
            Transform current = queue.Dequeue();
            if (current == null || current.gameObject == null)
            {
                continue;
            }

            scannedNodes++;
            GameObject go = current.gameObject;
            string relativePath = current == topPopupTransform
                ? "."
                : GetRelativePath(topPopupTransform, current);

            if (go.activeInHierarchy)
            {
                string? directText = ExtractDirectText(go);
                if (!string.IsNullOrEmpty(directText))
                {
                    rawTexts.Add(new UiPopupTextEntry(relativePath, directText));
                }
            }

            if (current != topPopupTransform && buttons.Count < MaxPopupButtons)
            {
                var appBtn = go.GetComponent<AppButton>();
                if (appBtn != null)
                {
                    bool? raycastActive = appBtn.HasRaycastReceiver ? appBtn.RaycastActiveSelf : null;
                    string? btnLabel = ExtractButtonLabel(current);
                    buttons.Add(new UiPopupButtonSummary(
                        RelativePath: relativePath,
                        IsActiveInHierarchy: go.activeInHierarchy,
                        Interactable: appBtn.interactable,
                        RaycastActive: raycastActive,
                        TextSummary: btnLabel));
                }
                else
                {
                    var uguiBtn = go.GetComponent<Button>();
                    if (uguiBtn != null)
                    {
                        string? btnLabel = ExtractButtonLabel(current);
                        buttons.Add(new UiPopupButtonSummary(
                            RelativePath: relativePath,
                            IsActiveInHierarchy: go.activeInHierarchy,
                            Interactable: uguiBtn.interactable,
                            RaycastActive: null,
                            TextSummary: btnLabel));
                    }
                }
            }

            if (go.activeInHierarchy)
            {
                for (int i = 0; i < current.childCount; i++)
                {
                    Transform child = current.GetChild(i);
                    if (child != null)
                    {
                        queue.Enqueue(child);
                    }
                }
            }
        }

        var collapsedTexts = UiDumpFormatter.CollapsePopupTexts(rawTexts, MaxPopupVisibleTexts);
        return new UiPopupSummary(
            PopupPath: GetGameObjectPath(topPopupTransform),
            Components: rootInspected.Components,
            VisibleTexts: collapsedTexts,
            Buttons: buttons);
    }

    private static string? ExtractButtonLabel(Transform buttonRoot)
    {
        var candidates = new List<string>();
        var queue = new Queue<(Transform Node, int Depth)>();
        queue.Enqueue((buttonRoot, 0));

        while (queue.Count > 0 && candidates.Count < 3)
        {
            var (current, depth) = queue.Dequeue();
            if (current == null || current.gameObject == null)
            {
                continue;
            }

            if (current != buttonRoot && !current.gameObject.activeSelf)
            {
                continue;
            }

            string? direct = ExtractDirectText(current.gameObject);
            AddDistinctText(candidates, direct);

            if (depth >= 4)
            {
                continue;
            }

            for (int i = 0; i < current.childCount; i++)
            {
                Transform child = current.GetChild(i);
                if (child != null)
                {
                    queue.Enqueue((child, depth + 1));
                }
            }
        }

        return candidates.Count > 0
            ? UiDumpFormatter.NormalizeSingleLineText(string.Join(" | ", candidates))
            : null;
    }

    private static string? ExtractDirectText(GameObject go)
    {
        var candidates = new List<string>();
        var components = go.GetComponents<Component>();
        if (components != null)
        {
            for (int i = 0; i < components.Count; i++)
            {
                var comp = components[i];
                if (comp == null)
                {
                    continue;
                }

                var tmpText = comp.TryCast<TMP_Text>();
                if (tmpText != null)
                {
                    AddDistinctText(candidates, tmpText.text);
                    continue;
                }

                var localizeText = comp.TryCast<LocalizeText>();
                if (localizeText != null && localizeText._tmpro != null)
                {
                    AddDistinctText(candidates, localizeText._tmpro.text);
                    continue;
                }

                var uiText = comp.TryCast<Text>();
                if (uiText != null)
                {
                    AddDistinctText(candidates, uiText.text);
                }
            }
        }

        return candidates.Count > 0
            ? UiDumpFormatter.NormalizeSingleLineText(string.Join(" | ", candidates))
            : null;
    }

    private static IReadOnlyList<string> DetectActiveScenes()
    {
        var scenes = new List<string>();
        Scene activeScene = SceneManager.GetActiveScene();
        string? activeName = activeScene.IsValid() ? activeScene.name : null;

        int sceneCount = SceneManager.sceneCount;
        for (int i = 0; i < sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(scene.name))
            {
                continue;
            }

            bool isActive = activeName != null && string.Equals(scene.name, activeName, StringComparison.Ordinal);
            scenes.Add(isActive ? $"{scene.name}*" : scene.name);
        }

        return scenes;
    }

    private static IReadOnlyList<string> DetectActivePages()
    {
        var pages = new List<string>();

        var globalMenu = GameObject.Find("Engine/View/Canvas/Front/GlobalMenu");
        if (globalMenu != null && globalMenu.activeInHierarchy)
        {
            pages.Add("GlobalMenu");
        }

        var popupService = GameObject.Find("Engine/View/Canvas/Front/PopupService");
        if (popupService != null && popupService.activeInHierarchy)
        {
            var serviceComp = popupService.GetComponent<PopupService>();
            if (serviceComp != null)
            {
                CollectActiveChildPages(serviceComp._exitPopupRoot, "ExitPopupRoot", pages);
                CollectActiveChildPages(serviceComp._errorPopupRoot, "System UI/ErrorPopupRoot", pages);
                CollectActiveChildPages(serviceComp._normalPopupRoot, "PopupService/NormalRoot", pages);
            }
            else
            {
                Transform serviceTransform = popupService.transform;
                for (int r = 0; r < serviceTransform.childCount; r++)
                {
                    Transform rootChild = serviceTransform.GetChild(r);
                    CollectActiveChildPages(rootChild, rootChild != null ? $"PopupService/{rootChild.name}" : "PopupService", pages);
                }
            }
        }

        return pages;
    }

    private static void CollectActiveChildPages(Transform? rootChild, string prefix, List<string> pages)
    {
        if (rootChild == null || rootChild.gameObject == null || !rootChild.gameObject.activeInHierarchy)
        {
            return;
        }

        for (int p = 0; p < rootChild.childCount; p++)
        {
            Transform popupChild = rootChild.GetChild(p);
            if (popupChild != null && popupChild.gameObject != null && popupChild.gameObject.activeInHierarchy)
            {
                pages.Add($"{prefix}/{popupChild.gameObject.name}");
            }
        }
    }

    private static void CollectSubtree(
        Transform containerRoot,
        Transform startNode,
        int initialDepth,
        List<UiChildNodeSummary> output)
    {
        if (startNode == null || output.Count >= MaxSubtreeNodes)
        {
            return;
        }

        var queue = new Queue<(Transform Node, int Depth)>();
        queue.Enqueue((startNode, initialDepth));

        while (queue.Count > 0 && output.Count < MaxSubtreeNodes)
        {
            var (current, depth) = queue.Dequeue();
            if (current == null)
            {
                continue;
            }

            var go = current.gameObject;
            if (go == null)
            {
                continue;
            }

            var inspected = InspectGameObject(go);
            string relativePath = depth == 0
                ? "."
                : GetRelativePath(containerRoot, current);

            output.Add(new UiChildNodeSummary(
                RelativePath: relativePath,
                IsActiveSelf: go.activeSelf,
                IsActiveInHierarchy: go.activeInHierarchy,
                Components: inspected.Components,
                TextSummary: inspected.TextSummary,
                ButtonInteractable: inspected.ButtonInteractable,
                ButtonRaycastActive: inspected.ButtonRaycastActive,
                ExtraInfo: inspected.ExtraInfo));

            if (depth >= MaxSubtreeDepth)
            {
                continue;
            }

            for (int i = 0; i < current.childCount; i++)
            {
                Transform child = current.GetChild(i);
                if (child != null)
                {
                    queue.Enqueue((child, depth + 1));
                }
            }
        }
    }

    private static InspectedNode InspectGameObject(GameObject go)
    {
        var componentNames = new List<string>();
        var textCandidates = new List<string>();
        var extraParts = new List<string>();
        bool? buttonInteractable = null;
        bool? buttonRaycastActive = null;

        var components = go.GetComponents<Component>();
        if (components != null)
        {
            for (int i = 0; i < components.Count; i++)
            {
                var comp = components[i];
                if (comp == null)
                {
                    continue;
                }

                string? typeName = comp.GetIl2CppType()?.FullName;
                if (string.IsNullOrEmpty(typeName))
                {
                    continue;
                }

                if (typeName is not ("UnityEngine.Transform" or "UnityEngine.RectTransform" or "UnityEngine.CanvasRenderer"))
                {
                    componentNames.Add(typeName);
                }

                if (!buttonInteractable.HasValue)
                {
                    var appButton = comp.TryCast<AppButton>();
                    if (appButton != null)
                    {
                        buttonInteractable = appButton.interactable;
                        if (appButton.HasRaycastReceiver)
                        {
                            buttonRaycastActive = appButton.RaycastActiveSelf;
                        }
                    }
                    else
                    {
                        var button = comp.TryCast<Button>();
                        if (button != null)
                        {
                            buttonInteractable = button.interactable;
                        }
                    }
                }

                var spriteRenderer = comp.TryCast<SpriteRenderer>();
                if (spriteRenderer != null && spriteRenderer.sprite != null)
                {
                    string? spriteName = UiDumpFormatter.NormalizeSingleLineText(spriteRenderer.sprite.name, maxLength: 48);
                    if (!string.IsNullOrEmpty(spriteName))
                    {
                        extraParts.Add($"Sprite=\"{spriteName}\"");
                    }
                }

                var homeChara = comp.TryCast<HomeCharacterViewController>();
                if (homeChara != null && homeChara.Model != null)
                {
                    HomeCharacterModel model = homeChara.Model;
                    extraParts.Add($"HomeChara(EventType={model.HomeEventType}, HasEvent={model.HasEvent}, CharaId={model.MCharacterId})");
                }
                else
                {
                    var fixedChara = comp.TryCast<HomeFixedCharacterViewController>();
                    if (fixedChara != null && fixedChara.Model != null)
                    {
                        HomeFixedCharacterModel model = fixedChara.Model;
                        extraParts.Add($"HomeFixedChara(EventType={model.HomeEventType}, HasEvent={model.HasEvent}, CharaId={model.MCharacterId}, VisitorId={model.MVisitorId})");
                    }
                }

                var disasterThumb = comp.TryCast<DisasterThumbnail>();
                if (disasterThumb != null && disasterThumb._specialLvTextRoot != null)
                {
                    extraParts.Add($"DisasterThumb(SpecialLvActive={disasterThumb._specialLvTextRoot.activeInHierarchy})");
                }

                var tmpText = comp.TryCast<TMP_Text>();
                if (tmpText != null)
                {
                    AddDistinctText(textCandidates, tmpText.text);
                    continue;
                }

                var localizeText = comp.TryCast<LocalizeText>();
                if (localizeText != null && localizeText._tmpro != null)
                {
                    AddDistinctText(textCandidates, localizeText._tmpro.text);
                    continue;
                }

                var uiText = comp.TryCast<Text>();
                if (uiText != null)
                {
                    AddDistinctText(candidates: textCandidates, rawText: uiText.text);
                }
            }
        }

        string? textSummary = textCandidates.Count > 0
            ? UiDumpFormatter.NormalizeSingleLineText(string.Join(" | ", textCandidates))
            : null;

        string? extraInfo = extraParts.Count > 0
            ? string.Join(", ", extraParts)
            : null;

        return new InspectedNode(componentNames, textSummary, buttonInteractable, buttonRaycastActive, extraInfo);
    }

    private static void AddDistinctText(List<string> candidates, string? rawText)
    {
        string? normalized = UiDumpFormatter.NormalizeSingleLineText(rawText);
        if (string.IsNullOrEmpty(normalized))
        {
            return;
        }

        for (int i = 0; i < candidates.Count; i++)
        {
            if (string.Equals(candidates[i], normalized, StringComparison.Ordinal))
            {
                return;
            }
        }

        candidates.Add(normalized);
    }

    private static string GetGameObjectPath(Transform target)
    {
        var segments = new List<string>();
        Transform? current = target;
        while (current != null)
        {
            segments.Add(current.name);
            current = current.parent;
        }

        segments.Reverse();
        return UiDumpFormatter.BuildHierarchyPath(segments);
    }

    private static string GetRelativePath(Transform root, Transform descendant)
    {
        var segments = new List<string>();
        Transform? current = descendant;
        while (current != null && current != root)
        {
            segments.Add(current.name);
            current = current.parent;
        }

        segments.Reverse();
        return UiDumpFormatter.BuildHierarchyPath(segments);
    }
}

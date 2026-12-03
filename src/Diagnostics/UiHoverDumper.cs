using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using Project;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace IfYouGazeLongIntoAbyss3.Diagnostics;

public static class UiHoverDumper
{
    private const int MaxRaycastHits = 8;
    private const int MaxSubtreeDepth = 5;
    private const int MaxSubtreeNodes = 60;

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

                var (components, textSummary, buttonInteractable) = InspectGameObject(go);
                hits.Add(new UiRaycastHitInfo(
                    Index: hits.Count,
                    FullPath: GetGameObjectPath(go.transform),
                    IsActiveInHierarchy: go.activeInHierarchy,
                    Depth: result.depth,
                    SortingLayer: result.sortingLayer,
                    SortingOrder: result.sortingOrder,
                    Components: components,
                    TextSummary: textSummary,
                    ButtonInteractable: buttonInteractable));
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

                    var (components, textSummary, buttonInteractable) = InspectGameObject(currentGo);
                    ancestorChain.Add(new UiAncestorCandidate(
                        Name: currentGo.name,
                        FullPath: GetGameObjectPath(current),
                        Components: components,
                        TextSummary: textSummary,
                        ButtonInteractable: buttonInteractable));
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
                ContainerSubtree: containerSubtree);

            string report = UiDumpFormatter.FormatReport(snapshot);

            Plugin.Log.LogInfo("\n" + report);

            string logDir = Path.Combine(Paths.PluginPath, MyPluginInfo.PLUGIN_NAME);
            Directory.CreateDirectory(logDir);
            string dumpLogPath = Path.Combine(logDir, "ui-dumps.log");
            File.AppendAllText(dumpLogPath, report + Environment.NewLine + Environment.NewLine, Encoding.UTF8);

            GUIUtility.systemCopyBuffer = report;

            return (true, $"已Dump UI ({hits.Count}命中) -> 日志&剪贴板");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[UiHoverDumper] Failed to dump UI: {ex}");
            return (false, "UI Dump失败，请查看日志");
        }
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
            Transform serviceTransform = popupService.transform;
            for (int r = 0; r < serviceTransform.childCount; r++)
            {
                Transform rootChild = serviceTransform.GetChild(r);
                if (rootChild == null || rootChild.gameObject == null || !rootChild.gameObject.activeInHierarchy)
                {
                    continue;
                }

                for (int p = 0; p < rootChild.childCount; p++)
                {
                    Transform popupChild = rootChild.GetChild(p);
                    if (popupChild != null && popupChild.gameObject != null && popupChild.gameObject.activeInHierarchy)
                    {
                        pages.Add($"PopupService/{rootChild.name}/{popupChild.gameObject.name}");
                    }
                }
            }
        }

        return pages;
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

        // BFS captures sibling states (e.g. TextNormal / TextSelected / Lock) before deep descendants exhaust MaxSubtreeNodes.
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

            var (components, textSummary, buttonInteractable) = InspectGameObject(go);
            string relativePath = depth == 0
                ? "."
                : GetRelativePath(containerRoot, current);

            output.Add(new UiChildNodeSummary(
                RelativePath: relativePath,
                IsActiveSelf: go.activeSelf,
                IsActiveInHierarchy: go.activeInHierarchy,
                Components: components,
                TextSummary: textSummary,
                ButtonInteractable: buttonInteractable));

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

    private static (IReadOnlyList<string> Components, string? TextSummary, bool? ButtonInteractable) InspectGameObject(GameObject go)
    {
        var componentNames = new List<string>();
        var textCandidates = new List<string>();
        bool? buttonInteractable = null;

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
                    var button = comp.TryCast<Button>();
                    if (button != null)
                    {
                        buttonInteractable = button.interactable;
                    }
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
                    AddDistinctText(textCandidates, uiText.text);
                }
            }
        }

        string? textSummary = textCandidates.Count > 0
            ? UiDumpFormatter.NormalizeSingleLineText(string.Join(" | ", textCandidates))
            : null;

        return (componentNames, textSummary, buttonInteractable);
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

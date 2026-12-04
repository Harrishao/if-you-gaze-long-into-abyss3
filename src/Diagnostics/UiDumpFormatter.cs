using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace IfYouGazeLongIntoAbyss3.Diagnostics;

public static class UiDumpFormatter
{
    public static string BuildHierarchyPath(IEnumerable<string> rootToLeafNames)
    {
        ArgumentNullException.ThrowIfNull(rootToLeafNames);
        return string.Join("/", rootToLeafNames.Where(name => !string.IsNullOrWhiteSpace(name)));
    }

    public static string? NormalizeSingleLineText(string? raw, int maxLength = 80)
    {
        if (maxLength < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLength));
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string normalized = raw
            .Trim()
            .Replace("\r\n", "\\n")
            .Replace("\r", "\\n")
            .Replace("\n", "\\n");

        return normalized.Length <= maxLength
            ? normalized
            : $"{normalized[..maxLength]}...";
    }

    public static IReadOnlyList<UiPopupTextEntry> CollapsePopupTexts(
        IReadOnlyList<UiPopupTextEntry> rawEntries,
        int maxEntries = 15)
    {
        ArgumentNullException.ThrowIfNull(rawEntries);
        if (maxEntries < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEntries));
        }

        if (maxEntries == 0 || rawEntries.Count == 0)
        {
            return Array.Empty<UiPopupTextEntry>();
        }

        var result = new List<UiPopupTextEntry>();
        var seenKeys = new HashSet<(string ScopePath, string GroupTag, string Text)>();

        for (int i = 0; i < rawEntries.Count && result.Count < maxEntries; i++)
        {
            var entry = rawEntries[i];
            string? normalized = NormalizeSingleLineText(entry.Text);
            if (string.IsNullOrEmpty(normalized))
            {
                continue;
            }

            string path = entry.RelativePath ?? string.Empty;
            int lastSlash = path.LastIndexOf('/');
            string parentPath = lastSlash >= 0 ? path[..lastSlash] : string.Empty;
            string leafName = lastSlash >= 0 ? path[(lastSlash + 1)..] : path;

            var dedupKey = IsButtonStateTextLeaf(leafName)
                ? (parentPath, "<button-state>", normalized)
                : (path, string.Empty, normalized);

            if (seenKeys.Add(dedupKey))
            {
                result.Add(new UiPopupTextEntry(path, normalized));
            }
        }

        return result;
    }

    private static bool IsButtonStateTextLeaf(string leafName)
    {
        return leafName is
            "TextNormal" or
            "TextSelected" or
            "TextDisabled" or
            "TextHighlighted" or
            "TextPressed";
    }

    public static int SelectInteractiveContainerIndex(IReadOnlyList<UiAncestorCandidate> leafToRoot, int maxStepsUp = 5)
    {
        ArgumentNullException.ThrowIfNull(leafToRoot);
        if (maxStepsUp < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxStepsUp));
        }

        if (leafToRoot.Count == 0)
        {
            return -1;
        }

        int effectiveLimit = Math.Min(maxStepsUp, leafToRoot.Count - 1);
        for (int i = 1; i <= effectiveLimit; i++)
        {
            if (HasComponent(leafToRoot[i].Components, "UnityEngine.Canvas"))
            {
                effectiveLimit = i - 1;
                break;
            }
        }

        // Priority 1: Prefer explicit interactive controls (AppButton wraps RaycastReceiver/Parts/TextNormal up to 4-5 levels deep).
        for (int i = 0; i <= effectiveLimit; i++)
        {
            if (HasExplicitInteractiveComponent(leafToRoot[i].Components))
            {
                return i;
            }
        }

        // Priority 2: Fall back to custom game view/container components while skipping leaf visual/localization helpers.
        for (int i = 0; i <= effectiveLimit; i++)
        {
            if (HasCustomContainerComponent(leafToRoot[i].Components))
            {
                return i;
            }
        }

        return effectiveLimit >= 1 ? 1 : 0;
    }

    private static bool HasComponent(IReadOnlyList<string> components, string typeName)
    {
        for (int i = 0; i < components.Count; i++)
        {
            if (string.Equals(components[i], typeName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasExplicitInteractiveComponent(IReadOnlyList<string> components)
    {
        for (int i = 0; i < components.Count; i++)
        {
            if (components[i] is
                "Project.AppButton" or
                "UnityEngine.UI.Button" or
                "UnityEngine.UI.Toggle" or
                "UnityEngine.UI.Slider" or
                "UnityEngine.UI.Dropdown" or
                "TMPro.TMP_Dropdown" or
                "UnityEngine.UI.InputField" or
                "TMPro.TMP_InputField" or
                "UnityEngine.EventSystems.EventTrigger")
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasCustomContainerComponent(IReadOnlyList<string> components)
    {
        for (int i = 0; i < components.Count; i++)
        {
            string component = components[i];
            bool isFrameworkType =
                component.StartsWith("UnityEngine.", StringComparison.Ordinal) ||
                component.StartsWith("TMPro.", StringComparison.Ordinal) ||
                component.StartsWith("System.", StringComparison.Ordinal) ||
                component.StartsWith("Il2Cpp", StringComparison.Ordinal) ||
                component.StartsWith("Coffee.", StringComparison.Ordinal) ||
                component.StartsWith("DG.Tweening.", StringComparison.Ordinal) ||
                component.StartsWith("UniRx.", StringComparison.Ordinal);

            if (isFrameworkType)
            {
                continue;
            }

            bool isLeafHelper = component is
                "Absl.UI.RaycastReceiver" or
                "Project.LocalizeText" or
                "Project.ToggleColor" or
                "Project.ToggleObject" or
                "Project.MultipleToggleObjects" or
                "Project.TextureEffectValueController" or
                "Project.RawImageToCameraTextureSetter";

            if (!isLeafHelper)
            {
                return true;
            }
        }

        return false;
    }

    public static string FormatReport(UiDumpSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var sb = new StringBuilder();
        sb.AppendLine($"========== [UI DUMP {snapshot.Timestamp}] ==========");
        sb.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Mouse: ({snapshot.MouseX:0.##}, {snapshot.MouseY:0.##}) | Screen: {snapshot.ScreenWidth}x{snapshot.ScreenHeight}"));

        string activeScenesText = snapshot.ActiveScenes.Count > 0
            ? string.Join(", ", snapshot.ActiveScenes)
            : "(none detected)";
        sb.AppendLine($"ActiveScenes: {activeScenesText}");

        string activePagesText = snapshot.ActivePages.Count > 0
            ? string.Join(", ", snapshot.ActivePages)
            : "(none detected)";
        sb.AppendLine($"ActivePages: {activePagesText}");

        sb.AppendLine($"RaycastHits ({snapshot.RaycastHits.Count}):");
        if (snapshot.RaycastHits.Count == 0)
        {
            sb.AppendLine("  (无 UI 射线命中)");
        }
        else
        {
            for (int i = 0; i < snapshot.RaycastHits.Count; i++)
            {
                var hit = snapshot.RaycastHits[i];
                string activeTag = hit.IsActiveInHierarchy ? "ACTIVE" : "inactive";
                sb.AppendLine($"  #{hit.Index} {hit.FullPath}");
                sb.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"    [{activeTag}] Depth={hit.Depth}, Layer={hit.SortingLayer}, Order={hit.SortingOrder}"));
                sb.AppendLine($"    {FormatNodeDetails(hit.Components, hit.TextSummary, hit.ButtonInteractable, hit.ButtonRaycastActive, hit.ExtraInfo)}");
            }
        }

        var worldHits = snapshot.WorldHits;
        int worldHitCount = worldHits?.Count ?? 0;
        if (worldHitCount > 0)
        {
            sb.AppendLine($"WorldHits ({worldHitCount}):");
            for (int i = 0; i < worldHitCount; i++)
            {
                var worldHit = worldHits![i];
                string activeTag = worldHit.IsActiveInHierarchy ? "ACTIVE" : "inactive";
                sb.AppendLine($"  #{worldHit.Index} {worldHit.FullPath}");
                sb.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"    [{activeTag}] Kind={worldHit.HitKind}, Camera={worldHit.CameraName}, Dist={worldHit.Distance:0.##}"));
                sb.AppendLine($"    {FormatNodeDetails(worldHit.Components, worldHit.TextSummary, worldHit.ButtonInteractable, worldHit.ButtonRaycastActive, worldHit.ExtraInfo)}");
            }
        }
        else if (snapshot.RaycastHits.Count == 0)
        {
            sb.AppendLine("WorldHits (0):");
            sb.AppendLine("  (无世界空间射线命中)");
        }

        if (snapshot.TopPopup != null)
        {
            var popup = snapshot.TopPopup;
            sb.AppendLine($"TopPopup [{popup.PopupPath}]:");
            string popupComponents = popup.Components.Count > 0
                ? string.Join(", ", popup.Components)
                : "no-components";
            sb.AppendLine($"  Components: [{popupComponents}]");

            sb.AppendLine($"  VisibleTexts ({popup.VisibleTexts.Count}):");
            for (int i = 0; i < popup.VisibleTexts.Count; i++)
            {
                var textEntry = popup.VisibleTexts[i];
                sb.AppendLine($"    - {textEntry.RelativePath}: \"{textEntry.Text}\"");
            }

            sb.AppendLine($"  Buttons ({popup.Buttons.Count}):");
            for (int i = 0; i < popup.Buttons.Count; i++)
            {
                var btn = popup.Buttons[i];
                string activeTag = btn.IsActiveInHierarchy ? "ACTIVE" : "inactive";
                string buttonMeta = FormatButtonMetadata(btn.Interactable, btn.RaycastActive);
                if (!string.IsNullOrEmpty(btn.TextSummary))
                {
                    sb.AppendLine($"    - [{activeTag}] {btn.RelativePath} | {buttonMeta} | Text=\"{btn.TextSummary}\"");
                }
                else
                {
                    sb.AppendLine($"    - [{activeTag}] {btn.RelativePath} | {buttonMeta}");
                }
            }
        }

        if (snapshot.AncestorChain.Count > 0)
        {
            var nonEmptyAncestors = snapshot.AncestorChain.Where(a => a.Components.Count > 0).ToList();
            if (nonEmptyAncestors.Count > 0)
            {
                sb.AppendLine("AncestorChain:");
                for (int i = 0; i < nonEmptyAncestors.Count; i++)
                {
                    var ancestor = nonEmptyAncestors[i];
                    sb.AppendLine($"  - {ancestor.FullPath} | {FormatNodeDetails(ancestor.Components, ancestor.TextSummary, ancestor.ButtonInteractable, ancestor.ButtonRaycastActive, ancestor.ExtraInfo)}");
                }
            }
        }

        if (snapshot.ContainerSubtree.Count > 0)
        {
            sb.AppendLine($"ContainerSubtree [{snapshot.ContainerPath ?? "(unknown)"}]:");
            for (int i = 0; i < snapshot.ContainerSubtree.Count; i++)
            {
                var child = snapshot.ContainerSubtree[i];
                string activeTag = child.IsActiveInHierarchy
                    ? "ACTIVE"
                    : child.IsActiveSelf ? "inactive (self=true)" : "inactive";
                sb.AppendLine($"  [{activeTag}] {child.RelativePath} | {FormatNodeDetails(child.Components, child.TextSummary, child.ButtonInteractable, child.ButtonRaycastActive, child.ExtraInfo)}");
            }
        }

        sb.Append("===================================================");
        return sb.ToString();
    }

    private static string FormatNodeDetails(
        IReadOnlyList<string> components,
        string? textSummary,
        bool? buttonInteractable,
        bool? buttonRaycastActive = null,
        string? extraInfo = null)
    {
        var sb = new StringBuilder();
        sb.Append('[');
        sb.Append(components.Count > 0 ? string.Join(", ", components) : "no-components");
        sb.Append(']');

        if (buttonInteractable.HasValue)
        {
            sb.Append($" | {FormatButtonMetadata(buttonInteractable.Value, buttonRaycastActive)}");
        }

        if (!string.IsNullOrEmpty(extraInfo))
        {
            sb.Append($" | {extraInfo}");
        }

        if (!string.IsNullOrEmpty(textSummary))
        {
            sb.Append($" | Text=\"{textSummary}\"");
        }

        return sb.ToString();
    }

    private static string FormatButtonMetadata(bool interactable, bool? raycastActive)
    {
        return raycastActive.HasValue
            ? $"Button(interactable={interactable}, raycast={raycastActive.Value})"
            : $"Button(interactable={interactable})";
    }
}

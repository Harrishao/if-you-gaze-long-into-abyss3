using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.Diagnostics;

public sealed record UiRaycastHitInfo(
    int Index,
    string FullPath,
    bool IsActiveInHierarchy,
    int Depth,
    int SortingLayer,
    int SortingOrder,
    IReadOnlyList<string> Components,
    string? TextSummary,
    bool? ButtonInteractable,
    bool? ButtonRaycastActive = null,
    string? ExtraInfo = null);

public sealed record UiWorldHitInfo(
    int Index,
    string HitKind,
    string CameraName,
    float Distance,
    string FullPath,
    bool IsActiveInHierarchy,
    IReadOnlyList<string> Components,
    string? TextSummary,
    bool? ButtonInteractable = null,
    bool? ButtonRaycastActive = null,
    string? ExtraInfo = null);

public sealed record UiAncestorCandidate(
    string Name,
    string FullPath,
    IReadOnlyList<string> Components,
    string? TextSummary,
    bool? ButtonInteractable = null,
    bool? ButtonRaycastActive = null,
    string? ExtraInfo = null);

public sealed record UiChildNodeSummary(
    string RelativePath,
    bool IsActiveSelf,
    bool IsActiveInHierarchy,
    IReadOnlyList<string> Components,
    string? TextSummary,
    bool? ButtonInteractable,
    bool? ButtonRaycastActive = null,
    string? ExtraInfo = null);

public sealed record UiPopupTextEntry(
    string RelativePath,
    string Text);

public sealed record UiPopupButtonSummary(
    string RelativePath,
    bool IsActiveInHierarchy,
    bool Interactable,
    bool? RaycastActive,
    string? TextSummary);

public sealed record UiPopupSummary(
    string PopupPath,
    IReadOnlyList<string> Components,
    IReadOnlyList<UiPopupTextEntry> VisibleTexts,
    IReadOnlyList<UiPopupButtonSummary> Buttons);

public sealed record UiDumpSnapshot(
    string Timestamp,
    int ScreenWidth,
    int ScreenHeight,
    float MouseX,
    float MouseY,
    IReadOnlyList<string> ActiveScenes,
    IReadOnlyList<string> ActivePages,
    IReadOnlyList<UiRaycastHitInfo> RaycastHits,
    IReadOnlyList<UiAncestorCandidate> AncestorChain,
    string? ContainerPath,
    IReadOnlyList<UiChildNodeSummary> ContainerSubtree,
    IReadOnlyList<UiWorldHitInfo>? WorldHits = null,
    UiPopupSummary? TopPopup = null);

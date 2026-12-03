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
    bool? ButtonInteractable);

public sealed record UiAncestorCandidate(
    string Name,
    string FullPath,
    IReadOnlyList<string> Components,
    string? TextSummary,
    bool? ButtonInteractable = null);

public sealed record UiChildNodeSummary(
    string RelativePath,
    bool IsActiveSelf,
    bool IsActiveInHierarchy,
    IReadOnlyList<string> Components,
    string? TextSummary,
    bool? ButtonInteractable);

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
    IReadOnlyList<UiChildNodeSummary> ContainerSubtree);

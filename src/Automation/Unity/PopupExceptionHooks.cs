using System;
using System.Collections.Generic;
using System.Reflection;
using Absf;
using HarmonyLib;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using Project;
using Project.Api;
using Project.Outgame;
using Project.Shop.Recommend;

namespace IfYouGazeLongIntoAbyss3.Automation.Unity;

public static class PopupExceptionHooks
{
    public const string HarmonyId = "com.harrishao.if-you-gaze-long-into-abyss3.popup-exception-hooks";
    private const int MaxTrackedEntries = 32;
    private static readonly TimeSpan PendingOriginTtl = TimeSpan.FromSeconds(15);

    private sealed record PendingOriginRecord(
        ErrorPopupOriginKind Origin,
        ErrorCodeCategory CodeCategory,
        int ErrorCode,
        bool HasRetryCallback,
        string? FatalTitle,
        string? FatalMessage,
        DateTimeOffset CapturedAtUtc);

    private static readonly object Gate = new();
    private static readonly Dictionary<IntPtr, (string? Title, string? Body)> OriginalTexts = new();
    private static readonly Queue<IntPtr> OriginalTextOrder = new();
    private static readonly Dictionary<IntPtr, PendingOriginRecord> ErrorOriginByPopupPtr = new();
    private static readonly Queue<IntPtr> ErrorOriginOrder = new();
    private static readonly Dictionary<IntPtr, bool> RecommendIsNotifyByPopupPtr = new();
    private static readonly Queue<IntPtr> RecommendOrder = new();

    private static bool _installed;
    private static Harmony? _harmony;
    private static PendingOriginRecord? _pendingOrigin;

    public static void Install()
    {
        if (_installed)
        {
            return;
        }

        _harmony = new Harmony(HarmonyId);
        int patched = 0;
        int total = 0;

#if SETTLEMENT_DIAGNOSTICS
        // Isolate the two ExceptionService entry points that marshal CancellationToken.
        Plugin.Log.LogInfo("[Settlement] comparison=without-async-error-popup-hooks");
#else
        TryPatchPrefix(
            ref total,
            ref patched,
            "ExceptionService.ShowApiClientTimeoutRetryOnlyPopupAsync",
            () => AccessTools.DeclaredMethod(typeof(ExceptionService), nameof(ExceptionService.ShowApiClientTimeoutRetryOnlyPopupAsync)),
            nameof(OnShowApiClientTimeoutRetryOnlyPrefix));
#endif

        // Retain the non-retryable reboot marker in both builds.
        TryPatchPrefix(
            ref total,
            ref patched,
            "ExceptionService.Project_IExceptionService_RequestErrorPopup",
            () => AccessTools.DeclaredMethod(typeof(ExceptionService), nameof(ExceptionService.Project_IExceptionService_RequestErrorPopup)),
            nameof(OnRequestErrorPopupVoidPrefix));

#if !SETTLEMENT_DIAGNOSTICS
        TryPatchPrefix(
            ref total,
            ref patched,
            "ExceptionService.Project_IExceptionService_RequestErrorPopupAsync",
            () => AccessTools.DeclaredMethod(typeof(ExceptionService), nameof(ExceptionService.Project_IExceptionService_RequestErrorPopupAsync)),
            nameof(OnRequestErrorPopupAsyncPrefix));
#endif

        // Keep the separate fatal-exception path unchanged for this comparison.
        TryPatchPrefix(
            ref total,
            ref patched,
            "AppSceneManager.OnSceneFatalExceptionAsync",
            () => AccessTools.DeclaredMethod(typeof(AppSceneManager), nameof(AppSceneManager.OnSceneFatalExceptionAsync)),
            nameof(OnSceneFatalExceptionPrefix));

        TryPatchPrefix(
            ref total,
            ref patched,
            "ErrorPopup.SetText",
            () => AccessTools.DeclaredMethod(typeof(ErrorPopup), nameof(ErrorPopup.SetText), new[] { typeof(string), typeof(string) }),
            nameof(OnErrorPopupSetTextPrefix));

        TryPatchPrefix(
            ref total,
            ref patched,
            "TextPopup.InitializeView",
            () => AccessTools.DeclaredMethod(typeof(TextPopup), nameof(TextPopup.InitializeView), new[] { typeof(string), typeof(string) }),
            nameof(OnTextPopupInitializeViewPrefix));

        TryPatchPrefix(
            ref total,
            ref patched,
            "TextWithNotePopup.InitializeView",
            () => AccessTools.DeclaredMethod(typeof(TextWithNotePopup), nameof(TextWithNotePopup.InitializeView), new[] { typeof(string), typeof(string), typeof(string) }),
            nameof(OnTextWithNotePopupInitializeViewPrefix));

        TryPatchPostfix(
            ref total,
            ref patched,
            "NormalRecommendPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(typeof(NormalRecommendPopupController), nameof(NormalRecommendPopupController.SetupPopupEvent), new[] { typeof(NormalRecommendPopup), typeof(Il2CppSystem.Action) }),
            nameof(OnNormalRecommendSetupPostfix));

        TryPatchPostfix(
            ref total,
            ref patched,
            "SkinRecommendPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(typeof(SkinRecommendPopupController), nameof(SkinRecommendPopupController.SetupPopupEvent), new[] { typeof(SkinRecommendPopup), typeof(Il2CppSystem.Action) }),
            nameof(OnSkinRecommendSetupPostfix));

        _installed = true;
        Plugin.Log.LogInfo($"[PopupExceptionHooks] Installed {patched}/{total} hooks.");
    }

    public static ErrorPopupHookMetadata? TryGetErrorMetadata(PopupBase? errorPopup)
    {
        if (errorPopup == null || errorPopup.Pointer == IntPtr.Zero)
        {
            return null;
        }

        IntPtr ptr = errorPopup.Pointer;
        DateTimeOffset now = DateTimeOffset.UtcNow;

        lock (Gate)
        {
            PendingOriginRecord? origin = null;
            if (ErrorOriginByPopupPtr.TryGetValue(ptr, out PendingOriginRecord? bound) &&
                now - bound.CapturedAtUtc <= TimeSpan.FromMinutes(10))
            {
                origin = bound;
            }
            else if (_pendingOrigin != null && now - _pendingOrigin.CapturedAtUtc <= PendingOriginTtl)
            {
                origin = _pendingOrigin;
                SetBounded(ErrorOriginByPopupPtr, ErrorOriginOrder, ptr, origin);
                _pendingOrigin = null;
            }

            OriginalTexts.TryGetValue(ptr, out var textEntry);
            if (origin == null && textEntry.Title == null && textEntry.Body == null)
            {
                return null;
            }

            return new ErrorPopupHookMetadata(
                Origin: origin?.Origin ?? ErrorPopupOriginKind.Unknown,
                CodeCategory: origin?.CodeCategory ?? ErrorCodeCategory.None,
                ErrorCode: origin?.ErrorCode ?? 0,
                HasRetryCallback: origin?.HasRetryCallback ?? false,
                OriginalTitle: textEntry.Title ?? origin?.FatalTitle,
                OriginalMessage: textEntry.Body ?? origin?.FatalMessage);
        }
    }

    public static bool TryGetOriginalText(PopupBase? popup, out string? title, out string? body)
    {
        title = null;
        body = null;
        if (popup == null || popup.Pointer == IntPtr.Zero)
        {
            return false;
        }

        lock (Gate)
        {
            if (OriginalTexts.TryGetValue(popup.Pointer, out var entry))
            {
                title = entry.Title;
                body = entry.Body;
                return true;
            }
        }

        return false;
    }

    public static bool? TryGetRecommendIsNotify(PopupBase? popup)
    {
        if (popup == null || popup.Pointer == IntPtr.Zero)
        {
            return null;
        }

        lock (Gate)
        {
            if (RecommendIsNotifyByPopupPtr.TryGetValue(popup.Pointer, out bool isNotify))
            {
                return isNotify;
            }
        }

        return null;
    }

    private static void TryPatchPrefix(ref int total, ref int patched, string label, Func<MethodInfo?> resolver, string prefixName)
    {
        total++;
        try
        {
            MethodInfo? target = resolver();
            if (target == null)
            {
                Plugin.Log.LogWarning($"[PopupExceptionHooks] Hook target not found: {label}");
                return;
            }

            _harmony!.Patch(target, prefix: new HarmonyMethod(typeof(PopupExceptionHooks), prefixName));
            patched++;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[PopupExceptionHooks] Failed to patch {label}: {ex.Message}");
        }
    }

    private static void TryPatchPostfix(ref int total, ref int patched, string label, Func<MethodInfo?> resolver, string postfixName)
    {
        total++;
        try
        {
            MethodInfo? target = resolver();
            if (target == null)
            {
                Plugin.Log.LogWarning($"[PopupExceptionHooks] Hook target not found: {label}");
                return;
            }

            _harmony!.Patch(target, postfix: new HarmonyMethod(typeof(PopupExceptionHooks), postfixName));
            patched++;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[PopupExceptionHooks] Failed to patch {label}: {ex.Message}");
        }
    }

    private static void OnShowApiClientTimeoutRetryOnlyPrefix()
    {
        Diagnostics.SettlementTrace.Timeout();
        try
        {
            lock (Gate)
            {
                _pendingOrigin = new PendingOriginRecord(
                    Origin: ErrorPopupOriginKind.ClientTimeoutRetryOnly,
                    CodeCategory: ErrorCodeCategory.RetryableTransient,
                    ErrorCode: EngineErrorCode.Api_ClientTimeout,
                    HasRetryCallback: true,
                    FatalTitle: null,
                    FatalMessage: null,
                    CapturedAtUtc: DateTimeOffset.UtcNow);
            }
        }
        catch
        {
            // Keep game flow untouched.
        }
    }

    private static void OnRequestErrorPopupVoidPrefix()
    {
        try
        {
            lock (Gate)
            {
                _pendingOrigin = new PendingOriginRecord(
                    Origin: ErrorPopupOriginKind.VoidRebootRequest,
                    CodeCategory: ErrorCodeCategory.FatalNonRetryable,
                    ErrorCode: 0,
                    HasRetryCallback: false,
                    FatalTitle: null,
                    FatalMessage: null,
                    CapturedAtUtc: DateTimeOffset.UtcNow);
            }
        }
        catch
        {
            // Keep game flow untouched.
        }
    }

    private static void OnRequestErrorPopupAsyncPrefix()
    {
        try
        {
            lock (Gate)
            {
                DateTimeOffset now = DateTimeOffset.UtcNow;
                // Do not overwrite a more specific origin captured moments ago (ClientTimeoutRetryOnly / FatalException*).
                if (_pendingOrigin != null &&
                    now - _pendingOrigin.CapturedAtUtc <= TimeSpan.FromSeconds(2) &&
                    _pendingOrigin.Origin is ErrorPopupOriginKind.ClientTimeoutRetryOnly
                        or ErrorPopupOriginKind.FatalExceptionWithRetry
                        or ErrorPopupOriginKind.FatalExceptionNoRetry)
                {
                    return;
                }

                _pendingOrigin = new PendingOriginRecord(
                    Origin: ErrorPopupOriginKind.AsyncRequest,
                    CodeCategory: ErrorCodeCategory.Unknown,
                    ErrorCode: 0,
                    HasRetryCallback: false,
                    FatalTitle: null,
                    FatalMessage: null,
                    CapturedAtUtc: now);
            }
        }
        catch
        {
            // Keep game flow untouched.
        }
    }

    private static void OnSceneFatalExceptionPrefix(FatalException? ex)
    {
        if (ex == null)
        {
            return;
        }

        try
        {
            int code = ex.ErrorCode;
            bool hasRetry = ex.Retry != null;
            ErrorCodeCategory category = ClassifyErrorCode(code);
            ErrorPopupOriginKind origin = hasRetry
                ? ErrorPopupOriginKind.FatalExceptionWithRetry
                : ErrorPopupOriginKind.FatalExceptionNoRetry;

            lock (Gate)
            {
                _pendingOrigin = new PendingOriginRecord(
                    Origin: origin,
                    CodeCategory: category,
                    ErrorCode: code,
                    HasRetryCallback: hasRetry,
                    FatalTitle: ex.Title,
                    FatalMessage: ex.Message,
                    CapturedAtUtc: DateTimeOffset.UtcNow);
            }
        }
        catch
        {
            // Keep game flow untouched.
        }
    }

    private static void OnErrorPopupSetTextPrefix(ErrorPopup? __instance, string? text, string? title)
    {
        if (__instance == null || __instance.Pointer == IntPtr.Zero)
        {
            return;
        }

        try
        {
            Diagnostics.SettlementTrace.ErrorText(__instance);
            IntPtr ptr = __instance.Pointer;
            DateTimeOffset now = DateTimeOffset.UtcNow;
            lock (Gate)
            {
                SetBounded(OriginalTexts, OriginalTextOrder, ptr, (title, text));
                if (_pendingOrigin != null && now - _pendingOrigin.CapturedAtUtc <= PendingOriginTtl)
                {
                    SetBounded(ErrorOriginByPopupPtr, ErrorOriginOrder, ptr, _pendingOrigin);
                    _pendingOrigin = null;
                }
            }
        }
        catch
        {
            // Keep game flow untouched.
        }
    }

    private static void OnTextPopupInitializeViewPrefix(TextPopup? __instance, string? title, string? text)
    {
        if (__instance == null || __instance.Pointer == IntPtr.Zero)
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                SetBounded(OriginalTexts, OriginalTextOrder, __instance.Pointer, (title, text));
            }
        }
        catch
        {
            // Keep game flow untouched.
        }
    }

    private static void OnTextWithNotePopupInitializeViewPrefix(
        TextWithNotePopup? __instance,
        string? title,
        string? text,
        string? note)
    {
        if (__instance == null || __instance.Pointer == IntPtr.Zero)
        {
            return;
        }

        try
        {
            string? combined = string.IsNullOrWhiteSpace(note)
                ? text
                : (string.IsNullOrWhiteSpace(text) ? note : $"{text}\n{note}");
            lock (Gate)
            {
                SetBounded(OriginalTexts, OriginalTextOrder, __instance.Pointer, (title, combined));
            }
        }
        catch
        {
            // Keep game flow untouched.
        }
    }

    private static void OnNormalRecommendSetupPostfix(NormalRecommendPopupController? __instance, NormalRecommendPopup? popup)
    {
        if (__instance == null || popup == null || popup.Pointer == IntPtr.Zero)
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                SetBounded(RecommendIsNotifyByPopupPtr, RecommendOrder, popup.Pointer, __instance._isNotify);
            }
        }
        catch
        {
            // Keep game flow untouched.
        }
    }

    private static void OnSkinRecommendSetupPostfix(SkinRecommendPopupController? __instance, SkinRecommendPopup? popup)
    {
        if (__instance == null || popup == null || popup.Pointer == IntPtr.Zero)
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                SetBounded(RecommendIsNotifyByPopupPtr, RecommendOrder, popup.Pointer, __instance._isNotify);
            }
        }
        catch
        {
            // Keep game flow untouched.
        }
    }

    private static ErrorCodeCategory ClassifyErrorCode(int errorCode)
    {
        if (errorCode == EngineErrorCode.Api_ClientTimeout ||
            errorCode == EngineErrorCode.Api_NetworkConnectionFailed ||
            errorCode == EngineErrorCode.Asset_LoadingFailed ||
            errorCode == EngineErrorCode.Asset_Download_Timeout ||
            errorCode == EngineErrorCode.Asset_Download_NoData ||
            errorCode == EngineErrorCode.Asset_Download_Others)
        {
            return ErrorCodeCategory.RetryableTransient;
        }

        if (errorCode == EngineErrorCode.Asset_Download_InsufficientStorage ||
            errorCode == EngineErrorCode.MessagePackSerializationException ||
            errorCode == ServerErrorCodeDefine.Maintenance ||
            errorCode == ServerErrorCodeDefine.SessionTokenInvalid ||
            errorCode == ServerErrorCodeDefine.SessionInvalid ||
            errorCode == ServerErrorCodeDefine.OtherDeviceLogin ||
            errorCode == ServerErrorCodeDefine.LoginExpired ||
            errorCode == ServerErrorCodeDefine.RequireVerification ||
            errorCode == ServerErrorCodeDefine.DeviceValidateFailed ||
            errorCode == ServerErrorCodeDefine.DeviceValidateParamsRequired)
        {
            return ErrorCodeCategory.FatalNonRetryable;
        }

        return errorCode == 0 ? ErrorCodeCategory.None : ErrorCodeCategory.Unknown;
    }

    private static void SetBounded<TValue>(
        Dictionary<IntPtr, TValue> map,
        Queue<IntPtr> order,
        IntPtr key,
        TValue value)
    {
        if (!map.ContainsKey(key))
        {
            order.Enqueue(key);
        }

        map[key] = value;

        while (order.Count > MaxTrackedEntries)
        {
            IntPtr oldest = order.Dequeue();
            map.Remove(oldest);
        }
    }
}

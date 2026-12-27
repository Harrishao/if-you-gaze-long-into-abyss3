using System;
using System.Collections.Generic;
using System.Reflection;
using Absf;
using Absf.Api;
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

    private static readonly object Gate = new();
    private static readonly Dictionary<IntPtr, (string? Title, string? Body)> OriginalTexts = new();
    private static readonly Queue<IntPtr> OriginalTextOrder = new();
    private static readonly ErrorPopupOriginTracker OriginTracker = new(MaxTrackedEntries);
    private static readonly Dictionary<IntPtr, bool> RecommendIsNotifyByPopupPtr = new();
    private static readonly Queue<IntPtr> RecommendOrder = new();

    private static bool _installed;
    private static Harmony? _harmony;

    public static void Install()
    {
        if (_installed)
        {
            return;
        }

        _harmony = new Harmony(HarmonyId);
        int patched = 0;
        int total = 0;

        // Avoid patching methods with 8-byte Il2CppSystem.ValueType parameters (e.g. CancellationToken):
        // Il2CppInterop.HarmonySupport 1.5.3 unconditionally marshals every original parameter on Windows x64
        // using Ldarg + il2cpp_value_box, corrupting by-value structs even when the prefix declares no parameters.
        // ExceptionService.ShowApiClientTimeoutRetryOnlyPopupAsync, Project_IExceptionService_RequestErrorPopupAsync,
        // and AppSceneManager.OnSceneFatalExceptionAsync are intentionally NOT hooked.

        // Reference-type HttpResult parameter is safe and replaces ShowApiClientTimeoutRetryOnlyPopupAsync origin tracking.
        TryPatchPrefix(
            ref total,
            ref patched,
            "ApiManager.Result",
            () => AccessTools.DeclaredMethod(typeof(ApiManager), nameof(ApiManager.Result), new[] { typeof(HttpResult) }),
            nameof(OnApiManagerResultPrefix));

        // Project.ErrorParam has 9 fields (> 8 bytes), so Windows x64 ABI passes it by pointer, matching Ldarg + il2cpp_value_box.
        TryPatchPrefix(
            ref total,
            ref patched,
            "ExceptionService.Project_IExceptionService_RequestErrorPopup",
            () => AccessTools.DeclaredMethod(typeof(ExceptionService), nameof(ExceptionService.Project_IExceptionService_RequestErrorPopup)),
            nameof(OnRequestErrorPopupVoidPrefix));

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
            OriginalTexts.TryGetValue(ptr, out var textEntry);
            return OriginTracker.TryGetMetadata(ptr.ToInt64(), textEntry.Title, textEntry.Body, now);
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

    private static void OnApiManagerResultPrefix(HttpResult? __0)
    {
        try
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            HttpError? error = __0?.error;
            if (error == null)
            {
                lock (Gate)
                {
                    OriginTracker.RecordApiResult(ApiResultErrorKind.None, ErrorCodeCategory.None, 0, now);
                }

                return;
            }

            ApiResultErrorKind errorKind = error.apiError switch
            {
                ApiError.ClientTimeoutError => ApiResultErrorKind.ClientTimeoutError,
                ApiError.WafCaptchaRequired => ApiResultErrorKind.WafCaptchaRequired,
                _ => ApiResultErrorKind.OtherApiError
            };
            int rawCode = error.code;
            ErrorCodeCategory category = ClassifyErrorCode(rawCode);
            int recordedCode = rawCode != 0
                ? rawCode
                : (errorKind == ApiResultErrorKind.ClientTimeoutError ? EngineErrorCode.Api_ClientTimeout : 0);

            lock (Gate)
            {
                OriginTracker.RecordApiResult(errorKind, category, recordedCode, now);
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
                OriginTracker.RecordVoidRebootRequest(DateTimeOffset.UtcNow);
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
            IntPtr ptr = __instance.Pointer;
            DateTimeOffset now = DateTimeOffset.UtcNow;
            lock (Gate)
            {
                SetBounded(OriginalTexts, OriginalTextOrder, ptr, (title, text));
                OriginTracker.BindPendingToPopup(ptr.ToInt64(), now);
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

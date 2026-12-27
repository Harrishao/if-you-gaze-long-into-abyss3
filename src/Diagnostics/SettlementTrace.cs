using System;
using System.Diagnostics;
using Absf.Api;
using HarmonyLib;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using IfYouGazeLongIntoAbyss3.Automation.Unity;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using IfYouGazeLongIntoAbyss3.Sl.Unity;
using Project;
using Project.Api;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.Diagnostics;

// Diagnostic builds only. Avoid patching additional UniTask methods or changing any return value.
internal static class SettlementTrace
{
    private const string Flag = "SETTLEMENT_DIAGNOSTICS";
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static long _capture;
    private static bool _inResult;
    private static bool _readFailed;
    private static SettlementTimeline _timeline = new();
    private static ErrorPopup? _tracked;
    private static string? _guardState;
    private static IntPtr _sentTask;
    private static long _sentAt;

    [Conditional(Flag)]
    internal static void Install()
    {
        var harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".settlement-trace");
        int count = 0;
        void Watch(Type type, string method, string prefix)
        {
            try
            {
                var target = AccessTools.DeclaredMethod(type, method) ?? throw new MissingMethodException();
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(SettlementTrace), prefix));
                count++;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[Settlement] unavailable {type.Name}.{method} ({ex.GetType().Name})");
            }
        }

        Watch(typeof(ApiManager), nameof(ApiManager.Send), nameof(Send));
        Watch(typeof(ApiManager), nameof(ApiManager.Response), nameof(Response));
        Watch(typeof(ApiManager), nameof(ApiManager.Result), nameof(Result));
        Watch(typeof(ApiManager), nameof(ApiManager.AbortInFlightApiRequest), nameof(AbortRequest));
        Watch(typeof(ApiManager), nameof(ApiManager.ResetTasks), nameof(ResetTasks));
        Watch(typeof(PopupService), nameof(PopupService.CloseAllPopups), nameof(CloseAll));
        Watch(typeof(PopupService), nameof(PopupService.CloseFrontMostPopup), nameof(CloseFront));
        Watch(typeof(PopupBase), nameof(PopupBase.Open), nameof(Open));
        Watch(typeof(PopupBase), nameof(PopupBase.Close), nameof(Close));
        Watch(typeof(PopupBase), nameof(PopupBase.ImmediatelyClose), nameof(ImmediatelyClose));
        Write($"diagnostics enabled hooks={count}/10");
    }

    [Conditional(Flag)]
    internal static void Capture(LootCaptureRecord record, SlDecisionKind decision)
    {
        _inResult = false;
        _capture = record.CaptureId;
        _readFailed = false;
        _guardState = null;
        _timeline = new SettlementTimeline();
        _sentTask = IntPtr.Zero;
        _tracked = null;
        Write($"floor={record.FloorLevel} battle={record.BattleCategory} sl={PluginConfig.EnableAbyssSl.Value} decision={decision}");
    }

    [Conditional(Flag)]
    internal static void ReturnedToMap()
    {
        Write("SL return to map requested");
        _capture = 0;
        _tracked = null;
    }

    [Conditional(Flag)]
    internal static void Scale(float target, string source)
    {
        try { Write($"timeScale write {Time.timeScale}->{target} by {source}"); }
        catch (Exception ex) { Failure(ex); }
    }

    [Conditional(Flag)]
    internal static void Timeout()
    {
        if (_capture == 0) return;
        _timeline.OnTimeout();
        Write("timeout retry-only requested");
    }

    [Conditional(Flag)]
    internal static void ErrorText(ErrorPopup popup)
    {
        if (_capture == 0) return;
        _tracked = popup;
        try { Write($"ErrorPopup.SetText closing={popup._IsClosing_k__BackingField}"); }
        catch (Exception ex) { Failure(ex); }
    }

    [Conditional(Flag)]
    internal static void Guard(GlobalPopupSnapshot snapshot, GlobalPopupGuardContext context, GlobalPopupDecision decision)
    {
        if (_capture == 0) return;
        if (snapshot.Kind != GlobalPopupKind.ErrorPopup)
        {
            if (_guardState != null) Write("guard no longer sees ErrorPopup");
            _guardState = null;
            return;
        }

        string state = $"closing={snapshot.IsClosing} clickable={snapshot.ConfirmButtonClickable} " +
            $"blocked={snapshot.IsInputBlocked} sl={context.AbyssSlActive} nav={context.AbyssNavActive} " +
            $"origin={snapshot.ErrorMetadata?.Origin} disposition={decision.Disposition} action={decision.Action}";
        if (_guardState == state) return;
        _guardState = state;
        Write("guard " + state);
    }

    [Conditional(Flag)]
    internal static void Retry() => Write("plugin dispatch ErrorPopup.Retry");

    [Conditional(Flag)]
    internal static void Tick(float dt)
    {
        try
        {
            if (_capture == 0) return;
            string scene = AbyssSlRuntimeHost.SafeActiveSceneName();
            bool result = AbyssSlCoordinator.IsNetherResultScene(scene);
            if (scene.Length == 0 || (!result && !_inResult)) return;
            _inResult = result;
            if (!result)
            {
                Write($"left result scene={scene}");
                _tracked = null;
                _capture = 0;
                return;
            }

            if (_tracked is not null && _tracked == null)
            {
                Write("ErrorPopup destroyed (Unity null)");
                _tracked = null;
            }

            var view = GameObject.Find(GameStateObserver.SystemViewPath)?.GetComponent<SystemView>();
            var transitions = view?.Transition?._showingTransitionTypes;
            int count = transitions?.Count ?? -1;
            var loading = GameObject.Find(GameStateObserver.EngineRootPath)?
                .GetComponentInChildren<Absf.Loading>(includeInactive: true);
            var popup = view?.Popup?._errorPopup;
            var frame = new SettlementFrame(scene, count > 0 ? transitions![count - 1] : -1,
                count, loading?._runningElementInfos?.Count ?? -1, view?.RaycastMask?._callCount ?? -1,
                popup != null && popup.gameObject.activeInHierarchy, popup != null && popup.IsClosing, Time.timeScale);
            var evt = _timeline.Observe(frame, dt);
            if (evt != SettlementEvent.None) Write($"{evt} {frame}");
        }
        catch (Exception ex) { Failure(ex); }
    }

    private static void Send(ApiManager __instance)
    {
        try
        {
            if (_capture == 0) return;
            var task = __instance._currentTask?.TryCast<ApiRequestTask<NetherClearBattleApiResponseEntity>>();
            if (task == null)
            {
                if (_inResult) Write("unconfirmed Send");
                return;
            }
            _sentTask = task.Pointer;
            _sentAt = Clock.ElapsedMilliseconds;
            Write($"clear-battle Send timeoutEnabled={__instance._shouldTimeout} limit={__instance._timeoutLimit}");
        }
        catch (Exception ex) { Failure(ex); }
    }

    private static void Response(ApiManager __instance, ApiResponseData __0)
    {
        try
        {
            if (_capture == 0) return;
            var task = __instance._currentTask?.TryCast<ApiRequestTask<NetherClearBattleApiResponseEntity>>();
            if (task == null && !_inResult) return;
            string api = task != null ? "clear-battle" : "unconfirmed";
            long elapsed = task != null && task.Pointer == _sentTask ? Clock.ElapsedMilliseconds - _sentAt : -1;
            Write($"{api} Response result={__0.ResultType} http={__0.ResponseCode} hasErrorText={!string.IsNullOrEmpty(__0.Error)} idleAbort={task?._isIdleTimeoutAbort} elapsedMs={elapsed}");
            _sentTask = IntPtr.Zero;
        }
        catch (Exception ex) { Failure(ex); }
    }

    private static void Result(HttpResult __0)
    {
        try
        {
            var error = __0?.error;
            if (error == null || _capture == 0) return;
            Write($"ApiManager.Result code={error.code} type={error.apiError}");
            // This arms logging only. The guard still checks the actual button and fatal markers.
            if (error.apiError == ApiError.ClientTimeoutError) _timeline.OnTimeout();
        }
        catch (Exception ex) { Failure(ex); }
    }

    private static void AbortRequest()
    {
        if (_capture != 0) WithStack("ApiManager.AbortInFlightApiRequest");
    }

    private static void ResetTasks()
    {
        if (_capture != 0) WithStack("ApiManager.ResetTasks");
    }

    private static void CloseAll()
    {
        if (_inResult || _tracked is not null) WithStack("PopupService.CloseAllPopups");
    }

    private static void CloseFront()
    {
        if (_inResult || _tracked is not null) WithStack("PopupService.CloseFrontMostPopup");
    }

    private static void Open(PopupBase __instance) => PopupAction(__instance, "Open");
    private static void Close(PopupBase __instance) => PopupAction(__instance, "Close");
    private static void ImmediatelyClose(PopupBase __instance) => PopupAction(__instance, "ImmediatelyClose");

    private static void PopupAction(PopupBase popup, string method)
    {
        try
        {
            if (_capture != 0 && popup.TryCast<ErrorPopup>() != null) WithStack("ErrorPopup." + method);
        }
        catch (Exception ex) { Failure(ex); }
    }

    private static void WithStack(string label)
    {
        Write(label);
        try
        {
            string stack = StackTraceUtility.ExtractStackTrace();
            if (!string.IsNullOrWhiteSpace(stack)) Write(stack[..Math.Min(2400, stack.Length)]);
            else UnityEngine.Debug.Log($"[Settlement] #{_capture} {label}");
        }
        catch (Exception ex) { Failure(ex); }
    }

    private static void Failure(Exception ex)
    {
        if (_readFailed) return;
        _readFailed = true;
        Write($"incomplete trace ({ex.GetType().Name})");
    }

    private static void Write(string message)
    {
        try { Plugin.Log.LogInfo($"[Settlement] {DateTime.Now:HH:mm:ss.fff} +{Clock.ElapsedMilliseconds}ms #{_capture} {message}"); }
        catch { /* Logging must never interrupt settlement. */ }
    }
}

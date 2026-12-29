using System;
using System.Linq;
using Absf;
using IfYouGazeLongIntoAbyss3.Automation.Unity;
using IfYouGazeLongIntoAbyss3.Reappraisal.Core;
using Project;
using Project.Equipment;
using Project.Outgame;
using Project.User;
using Screen = IfYouGazeLongIntoAbyss3.Reappraisal.Core.Screen;

namespace IfYouGazeLongIntoAbyss3.Reappraisal.Unity;

internal static class WashHost
{
    private static readonly WashSession Run = new();
    private static Binding? _target;
    private static WashItem[] _items = Array.Empty<WashItem>();
    private static int _tickets, _cost;
    private static float _interval;
    private static bool _busy;
    private static bool _started;
    private static IntPtr _controller;
    internal static bool Active => Run.Active;
    internal static bool ConsumeStarted()
    {
        bool started = _started;
        _started = false;
        return started;
    }
    internal static void Stop() => Stop("已停止，请在游戏中处理未确认的结果");
    internal static void Stop(string reason) { if (Active) Run.Stop(reason); }

    private static EquipmentDataStore Inventory()
    {
        var user = Engine.Get<UserData>();
        _tickets = user.ItemDataStore.GetByMasterId(110001L)?.Amount ?? 0;
        _cost = EquipmentDefine.AppraisalTicketCost;
        return user.EquipmentDataStore;
    }

    internal static WashStatus Status() => Snapshot(null, out _);
    internal static WashStatus Snapshot(WashPlan? start, out string? error)
    {
        error = null;
        string? blocked = null;
        if (Active)
        {
            if (start != null) error = "洗练正在进行";
        }
        else
        {
            _items = Array.Empty<WashItem>();
            try
            {
                if (!AppraisalHooks.Ready) blocked = "洗练接口无法绑定，请检查插件日志";
                else if (_busy) blocked = "请先停止其他自动任务";
                else if (GameStateObserver.DetectInputBlocked()) blocked = "等待游戏界面稳定";
                else
                {
                    var store = Inventory();
                    if (store.GetLotteryEnchantmentData().Count != 0) blocked = "请先处理游戏中待确认的鉴定结果";
                    else
                    {
                        var bindings = EquipmentReader.Read(store);
                        _items = bindings.Select(b => b.Item).ToArray();
                        if (_items.Length == 0) blocked = "请在游戏中打开装备详情或编队换装";
                        else if (start != null)
                        {
                            var selected = bindings.SingleOrDefault(b => b.Item.Key == start.Key);
                            if (selected?.Button == null) blocked = "目标已变化或不能再鉴定";
                            else
                            {
                                error = Run.Start(start, selected.Item, _tickets, _cost);
                                if (error == null)
                                {
                                    _target = selected;
                                    _controller = IntPtr.Zero;
                                    _interval = 0;
                                    _started = true;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                blocked = "无法读取装备，请重新打开详情";
                if (start != null) Plugin.Log.LogWarning($"[洗练] {ex}");
            }
            if (start != null && blocked != null) error = blocked;
        }
        return new(Active, Run.Message, _tickets, _cost, _items, Run.Plan, Run.History, Run.Spent, blocked, Run.LastItem);
    }

    internal static void SetBusy(bool busy)
    {
        _busy = busy;
        if (busy && Active) Run.Stop("其他自动任务已启动，停止洗练");
    }

    internal static void Tick(float dt, bool isGlobalGuardHandling = false, string? guardMessage = null)
    {
        if (!Active || _target == null) return;
        if (isGlobalGuardHandling)
        {
            _interval = 0;
            Run.PauseForGuard(guardMessage, dt);
            return;
        }
        _interval += dt;
        if (_interval < 0.15f) return;
        try
        {
            var frame = Observe(_target, out var button);
            var action = Run.Tick(frame, _interval);
            _interval = 0;
            if (!Active)
                Plugin.Log.LogInfo($"[洗练] {Run.Message} screen={frame.Screen} tickets={frame.Tickets} " +
                    $"receipt={frame.Receipt?.Epoch ?? 0} attempts={Run.History.Count}");
            if (action == WashAction.None) return;
            if (button == null || !button.IsInteractable() ||
                !GameActionExecutor.TryClickAppButton(button, $"洗练.{action}"))
                Run.Stop("按钮不可用，已停止");
        }
        catch (Exception ex)
        {
            Run.Stop("无法核实游戏状态，已停止");
            Plugin.Log.LogWarning($"[洗练] {ex}");
        }
    }

    private static WashFrame Observe(Binding target, out AppButton? button)
    {
        button = null;
        WashFrame Frame(Screen screen, Roll? roll = null, int before = -1, int after = -1) =>
            new(screen, _tickets, _cost, before, after, AppraisalHooks.Receipt, roll);
        var top = GameStateObserver.ResolveTopMostPopup();
        if (top != null && top.TryCast<ErrorPopup>() != null) return Frame(Screen.Wait);
        if (top != null && top.TryCast<UsePurchasePointPopup>() != null)
        {
            Run.Stop("出现点数消费弹窗，已停止");
            return Frame(Screen.Unsafe);
        }
        if (top != null && top.TryCast<EquipmentReAppraisalConfirmPopup>() == null &&
            top.TryCast<EquipmentAppraisalPopup>() == null &&
            top.GetInstanceID() != target.Root.GetInstanceID()) return Frame(Screen.Unsafe);
        if (GameStateObserver.DetectInputBlocked() || (top != null && top.IsClosing)) return Frame(Screen.Wait);
        if (!target.StillBound()) return Frame(Screen.Unsafe);
        var store = Inventory();
        var pending = EquipmentReader.Pending(store, target);
        if (top != null && top.TryCast<EquipmentReAppraisalConfirmPopup>() is { } ticket)
        {
            var owner = AppraisalHooks.TicketOwner;
            if (ticket.GetInstanceID() != AppraisalHooks.Ticket || !target.Owns(owner) ||
                (_controller != IntPtr.Zero && owner!.Pointer != _controller)) return Frame(Screen.Unsafe);
            _controller = owner!.Pointer;
            button = ticket.GetConfirmButton();
            if (!GameStateObserver.IsButtonClickable(button)) return Frame(Screen.Wait);
            if (!int.TryParse(EquipmentReader.Clean(ticket._beforeValueText.text), out int before) ||
                !int.TryParse(EquipmentReader.Clean(ticket._afterValueText.text), out int after)) return Frame(Screen.Unsafe);
            return Frame(Screen.Ticket, pending, before, after);
        }
        if (top != null && top.TryCast<EquipmentAppraisalPopup>() is { } result)
        {
            if (result.GetInstanceID() != AppraisalHooks.Result || !target.Owns(AppraisalHooks.ResultOwner) ||
                AppraisalHooks.ResultOwner!.Pointer != _controller) return Frame(Screen.Unsafe);
            button = result._reAppraisalButton;
            if (pending == null ||
                !GameStateObserver.IsButtonClickable(result.GetConfirmButton())) return Frame(Screen.Wait);
            return Frame(Screen.Result, pending);
        }
        if (top == null && target.Root.TryCast<PopupBase>() != null) return Frame(Screen.Wait);
        // The ticket can close before the result popup has finished loading.
        if (pending != null) return Frame(Screen.Wait);
        button = target.Button;
        return Frame(Screen.Detail);
    }
}

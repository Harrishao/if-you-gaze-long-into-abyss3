using System;
using System.Collections.Generic;
using System.Linq;

namespace IfYouGazeLongIntoAbyss3.Reappraisal.Core;

public sealed record Choice(int No, string Name, string Description, int[] Qualities);
public sealed record WashItem(string Key, string Side, string Name, int Rank, string Stat, int Value,
    int Slot, string[] Current, Choice[] Choices);
public sealed record WashPlan(string Key, int[] Targets, int MinQuality, int MaxAttempts, int Reserve);
public sealed record Roll(int No, int Quality, string Description, string Fingerprint);
public sealed record WashEntry(int Attempt, Roll Result, int Spent, bool Hit);
public sealed record WashStatus(bool Active, string Message, int Tickets, int Cost, WashItem[] Items,
    WashPlan? Plan, IReadOnlyList<WashEntry> History, int Spent, string? Blocked, string? LastItem);
public enum Screen { Wait, Unsafe, Detail, Ticket, Result }
public enum WashAction { None, Open, Draw, Retry }
public readonly record struct WashEffect(int ContentType, long EquipmentId, long GroupRow, long Group,
    long No, long Ability, long Effect, int Level)
{
    public static string Fingerprint(IEnumerable<WashEffect> effects) =>
        string.Join("|", effects.Select(e =>
            $"{e.ContentType}/{e.EquipmentId}/{e.GroupRow}/{e.Group}/{e.No}/{e.Ability}/{e.Effect}/{e.Level}")
            .OrderBy(part => part, StringComparer.Ordinal));
}
public sealed record WashReceipt(int Epoch, string Fingerprint);
public sealed record WashFrame(Screen Screen, int Tickets, int Cost, int Before, int After, WashReceipt? Receipt, Roll? Roll);

public sealed class WashSession
{
    private const float MaxPhaseTotalSeconds = 180f;
    private enum Phase { Detail, Ticket, Result }
    private Phase _phase;
    private int _balance, _cost, _epoch;
    private float _time;
    private WashFrame? _stable;
    private float _elapsed;
    private float _totalElapsed;
    private bool _inGuard;
    private string? _phaseMessage;
    private readonly List<WashEntry> _history = new();
    public IReadOnlyList<WashEntry> History => _history;
    public bool Active { get; private set; }
    public WashPlan? Plan { get; private set; }
    public int Spent { get; private set; }
    public string Message { get; private set; } = "";
    public string? LastItem { get; private set; }
    private Roll? Last => _history.Count > 0 ? _history[^1].Result : null;

    public string? Start(WashPlan plan, WashItem item, int tickets, int cost)
    {
        if (Active) return "已有洗练任务正在运行";
        if (plan.Key != item.Key || string.IsNullOrEmpty(plan.Key)) return "装备已切换，请重新选择";
        if (plan.MinQuality is < 1 or > 3 || plan.Targets is not { Length: > 0 and <= 128 } ||
            plan.Targets.Any(no => !item.Choices.Any(c => c.No == no && c.Qualities.Any(q => q >= plan.MinQuality))))
            return "请选择可获得的目标词条和品质";
        if (plan.MaxAttempts is < 1 or > 999 || plan.Reserve < 0) return "请检查次数上限和保留镜片数";
        if (cost <= 0 || tickets < cost || tickets - cost < plan.Reserve) return "可用镜片不足";
        Plan = plan;
        LastItem = $"{item.Side} · {item.Name} · 槽 {item.Slot}";
        _history.Clear();
        _balance = tickets;
        _cost = cost;
        Spent = 0;
        Active = true;
        Next(Phase.Detail, "正在核对装备");
        return null;
    }

    public WashAction Stop(string message)
    {
        Active = false;
        _inGuard = false;
        Message = message;
        return WashAction.None;
    }

    public WashAction PauseForGuard(string? message, float dt)
    {
        if (!Active) return WashAction.None;
        if (!_inGuard)
        {
            _inGuard = true;
            _phaseMessage = Message;
        }
        _stable = null;
        _time = 0;
        _totalElapsed += Math.Max(0f, dt);
        if (_totalElapsed > MaxPhaseTotalSeconds)
            return Stop("网络或异常弹窗处理超时，请核对游戏内结果和余额");
        if (!string.IsNullOrWhiteSpace(message))
            Message = message;
        return WashAction.None;
    }

    private void Next(Phase phase, string message)
    {
        _phase = phase;
        _stable = null;
        _time = _elapsed = _totalElapsed = 0;
        _inGuard = false;
        _phaseMessage = message;
        Message = message;
    }

    // Identical rolls still require separate pool updates and debits.
    private string? ResultWaitReason(WashFrame f)
    {
        if (f.Tickets == _balance) return "尚未检测到镜片扣费";
        if (f.Receipt == null || f.Receipt.Epoch <= _epoch) return "未收到本轮结果池更新";
        if (f.Screen != Screen.Result || f.Roll == null) return "结果界面或待确认词条尚未就绪";
        if (f.Receipt.Fingerprint != f.Roll.Fingerprint) return "结果池更新与待确认词条不一致";
        return null;
    }

    public WashAction Tick(WashFrame f, float dt)
    {
        if (!Active || Plan == null) return WashAction.None;
        if (_inGuard)
        {
            _inGuard = false;
            _elapsed = 0;
            _stable = null;
            _time = 0;
            if (_phaseMessage != null) Message = _phaseMessage;
        }
        _elapsed += dt;
        _totalElapsed += dt;
        if (f.Screen == Screen.Unsafe) return Stop("装备或弹窗发生变化，已停止");
        if (_totalElapsed > MaxPhaseTotalSeconds) return Stop("网络或异常弹窗处理超时，请核对游戏内结果和余额");
        if (_elapsed > 25)
        {
            var reason = _phase == Phase.Result ? ResultWaitReason(f) : null;
            return Stop($"等待超时，{reason ?? "界面未稳定"}，请核对游戏内结果和余额");
        }
        if (_stable != f) { _stable = f; _time = 0; }
        _time += dt;
        if (f.Screen == Screen.Wait || _time < 0.65f) return WashAction.None;
        if (f.Cost != _cost) return Stop("鉴定消耗已变化，已停止");
        if (_phase != Phase.Result && f.Tickets != _balance) return Stop("镜片数量异常，已停止");

        switch (_phase)
        {
            case Phase.Detail when f.Screen == Screen.Detail:
                Next(Phase.Ticket, "等待镜片确认");
                return WashAction.Open;
            case Phase.Ticket when f.Screen == Screen.Ticket:
                if (f.Before != _balance || f.After != _balance - _cost || f.After < Plan.Reserve ||
                    _history.Count >= Plan.MaxAttempts || f.Roll != Last)
                    return Stop("镜片预览或待确认结果不一致，未继续");
                _epoch = f.Receipt?.Epoch ?? 0;
                Next(Phase.Result, "等待本次鉴定结果");
                return WashAction.Draw;
            case Phase.Result when f.Roll != null && ResultWaitReason(f) == null:
                if (f.Tickets != _balance - _cost || f.Roll.Quality is < 1 or > 3)
                    return Stop("扣费或结果异常，请手动核对");
                _balance = f.Tickets;
                Spent += _cost;
                bool hit = Plan.Targets.Contains(f.Roll.No) && f.Roll.Quality >= Plan.MinQuality;
                _history.Add(new(_history.Count + 1, f.Roll, Spent, hit));
                if (hit) return Stop("已命中，请在游戏中确认结果");
                if (_history.Count >= Plan.MaxAttempts || _balance - _cost < Plan.Reserve)
                    return Stop("已达到次数或镜片上限，请在游戏中处理结果");
                Next(Phase.Ticket, "未命中，等待镜片确认");
                return WashAction.Retry;

        }
        return WashAction.None;
    }
}

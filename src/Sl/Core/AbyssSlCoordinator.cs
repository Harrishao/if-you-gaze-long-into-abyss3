using System;

namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public enum AbyssSlState
{
    Idle,
    WaitingForBattleScene,
    WaitingForBattleReady
}

public enum AbyssSlStepCommand
{
    None,
    ExecuteReturnToMap
}

public readonly record struct AbyssSlFrameInput(
    float UnscaledDeltaTime,
    string ActiveSceneName,
    bool IsBattleAreaReady,
    bool IsSlEnabled,
    bool IsTokenAuthorized,
    bool IsGlobalGuardHandling = false);

public readonly record struct AbyssSlFrameOutput(
    AbyssSlStepCommand Command,
    AbyssMode? ReturnMode,
    bool ShouldFreezeCombatTime,
    string StatusMessage);

public sealed class AbyssSlCoordinator
{
    public const string BattleSceneName = "ExplorationBattle";
    public const string ResultSceneTypoName = "ExplorarionNetherResult";
    public const string ResultSceneName = "ExplorationNetherResult";

    public static bool IsNetherResultScene(string sceneName) =>
        sceneName is ResultSceneTypoName or ResultSceneName;

    private NetherBattleToken _pendingToken;
    private float _totalWaitElapsed;
    private float _readyElapsed;

    public AbyssSlState State { get; private set; } = AbyssSlState.Idle;
    public NetherBattleToken PendingToken => _pendingToken;
    public float ReadySettleSeconds { get; set; } = 0.35f;
    public float TimeoutSeconds { get; set; } = 30f;
    public string StatusMessage { get; private set; } = "空闲";

    public void ArmReturn(NetherBattleToken token, string reason)
    {
        if (!token.IsValid)
        {
            Abort("无效的战斗令牌，已取消返回地图。");
            return;
        }

        _pendingToken = token;
        _totalWaitElapsed = 0f;
        _readyElapsed = 0f;
        State = AbyssSlState.WaitingForBattleScene;
        StatusMessage = string.IsNullOrWhiteSpace(reason) ? "等待进入战斗场景后返回地图" : reason;
    }

    public void Abort(string reason)
    {
        State = AbyssSlState.Idle;
        _pendingToken = default;
        _totalWaitElapsed = 0f;
        _readyElapsed = 0f;
        StatusMessage = string.IsNullOrWhiteSpace(reason) ? "已取消" : reason;
    }

    public AbyssSlFrameOutput Tick(AbyssSlFrameInput input)
    {
        if (State == AbyssSlState.Idle)
        {
            return new AbyssSlFrameOutput(AbyssSlStepCommand.None, null, false, StatusMessage);
        }

        if (!input.IsSlEnabled)
        {
            Abort("深渊 SL 已关闭，取消返回地图");
            return new AbyssSlFrameOutput(AbyssSlStepCommand.None, null, false, StatusMessage);
        }

        if (!input.IsTokenAuthorized || !_pendingToken.IsValid)
        {
            Abort("战斗令牌已失效，取消返回地图");
            return new AbyssSlFrameOutput(AbyssSlStepCommand.None, null, false, StatusMessage);
        }

        if (input.IsGlobalGuardHandling)
        {
            return new AbyssSlFrameOutput(AbyssSlStepCommand.None, null, false, "等待全局异常处理完成");
        }

        float dt = input.UnscaledDeltaTime > 0f ? input.UnscaledDeltaTime : 0f;
        string scene = input.ActiveSceneName ?? string.Empty;

        if (IsNetherResultScene(scene))
        {
            AbyssMode mode = _pendingToken.Mode;
            Abort("结算场景直接返回地图");
            return new AbyssSlFrameOutput(AbyssSlStepCommand.ExecuteReturnToMap, mode, false, StatusMessage);
        }

        if (State == AbyssSlState.WaitingForBattleScene)
        {
            if (string.Equals(scene, BattleSceneName, StringComparison.Ordinal))
            {
                State = AbyssSlState.WaitingForBattleReady;
                _readyElapsed = 0f;

                if (input.IsBattleAreaReady && ReadySettleSeconds <= 0f)
                {
                    AbyssMode mode = _pendingToken.Mode;
                    Abort($"战斗已就绪，正在返回 {mode.ToKey()} 地图");
                    return new AbyssSlFrameOutput(AbyssSlStepCommand.ExecuteReturnToMap, mode, false, StatusMessage);
                }

                StatusMessage = "已进入战斗，冻结时间等待加载就绪";
                return new AbyssSlFrameOutput(AbyssSlStepCommand.None, null, true, StatusMessage);
            }

            _totalWaitElapsed += dt;
            if (_totalWaitElapsed >= Math.Max(1f, TimeoutSeconds))
            {
                Abort("等待进入战斗场景超时，已安全取消");
                return new AbyssSlFrameOutput(AbyssSlStepCommand.None, null, false, StatusMessage);
            }

            return new AbyssSlFrameOutput(AbyssSlStepCommand.None, null, false, StatusMessage);
        }

        if (!string.Equals(scene, BattleSceneName, StringComparison.Ordinal))
        {
            Abort($"已离开战斗场景（{scene}），取消返回地图");
            return new AbyssSlFrameOutput(AbyssSlStepCommand.None, null, false, StatusMessage);
        }

        _totalWaitElapsed += dt;
        if (_totalWaitElapsed >= Math.Max(1f, TimeoutSeconds))
        {
            Abort("等待战斗加载就绪超时，已安全取消");
            return new AbyssSlFrameOutput(AbyssSlStepCommand.None, null, false, StatusMessage);
        }

        if (!input.IsBattleAreaReady)
        {
            _readyElapsed = 0f;
            StatusMessage = "冻结战斗中，等待区域初始化完成";
            return new AbyssSlFrameOutput(AbyssSlStepCommand.None, null, true, StatusMessage);
        }

        _readyElapsed += dt;
        float settle = Math.Max(0f, ReadySettleSeconds);
        if (_readyElapsed >= settle)
        {
            AbyssMode mode = _pendingToken.Mode;
            Abort($"战斗已就绪，正在返回 {mode.ToKey()} 地图");
            return new AbyssSlFrameOutput(AbyssSlStepCommand.ExecuteReturnToMap, mode, false, StatusMessage);
        }

        StatusMessage = $"战斗已就绪，内部缓冲中 ({_readyElapsed:0.00}/{settle:0.00}s)";
        return new AbyssSlFrameOutput(AbyssSlStepCommand.None, null, true, StatusMessage);
    }
}

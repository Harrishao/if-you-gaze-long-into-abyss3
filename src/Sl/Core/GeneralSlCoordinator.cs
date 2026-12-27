using System;

namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public enum GeneralSlState
{
    Idle,
    WaitingForBattleScene,
    WaitingForBattleReady,
    WaitingForRetry
}

public enum GeneralSlStepCommand
{
    None,
    ExecuteDefeat,
    ExecuteClickRetry
}

public readonly record struct GeneralSlFrameInput(
    float UnscaledDeltaTime,
    string ActiveSceneName,
    bool IsInBattleScene,
    bool IsBattleReady,
    bool IsResultScene,
    bool IsRetryButtonReady,
    bool IsRetryBlocked,
    string RetryBlockedReason,
    bool IsInOutgameHub,
    bool IsSlEnabled,
    bool IsTokenAuthorized,
    bool IsGlobalGuardHandling = false);

public readonly record struct GeneralSlFrameOutput(
    GeneralSlStepCommand Command,
    GeneralBattleEngineKind? Engine,
    bool ShouldFreezeCombatTime,
    string StatusMessage);

public sealed class GeneralSlCoordinator
{
    private GeneralBattleToken _pendingToken;
    private float _battleWaitElapsed;
    private float _readyElapsed;
    private float _retryWaitElapsed;
    private float _retryElapsed;

    public GeneralSlState State { get; private set; } = GeneralSlState.Idle;
    public GeneralBattleToken PendingToken => _pendingToken;
    public float ReadySettleSeconds { get; set; } = 0.5f;
    public float BattleTimeoutSeconds { get; set; } = 30f;
    public float RetrySettleSeconds { get; set; } = 1.2f;
    public float RetryTimeoutSeconds { get; set; } = 40f;
    public string StatusMessage { get; private set; } = "空闲";

    public void ArmReroll(GeneralBattleToken token, string reason)
    {
        if (!token.IsValid)
        {
            Abort("无效的战斗令牌，已取消通用 SL 重试。");
            return;
        }

        _pendingToken = token;
        _battleWaitElapsed = 0f;
        _readyElapsed = 0f;
        _retryWaitElapsed = 0f;
        _retryElapsed = 0f;
        State = GeneralSlState.WaitingForBattleScene;
        StatusMessage = string.IsNullOrWhiteSpace(reason) ? "等待战斗就绪后触发战败" : reason;
    }

    public void Abort(string reason)
    {
        State = GeneralSlState.Idle;
        _pendingToken = default;
        _battleWaitElapsed = 0f;
        _readyElapsed = 0f;
        _retryWaitElapsed = 0f;
        _retryElapsed = 0f;
        StatusMessage = string.IsNullOrWhiteSpace(reason) ? "已取消" : reason;
    }

    public GeneralSlFrameOutput Tick(GeneralSlFrameInput input)
    {
        if (State == GeneralSlState.Idle)
        {
            return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, StatusMessage);
        }

        if (!input.IsSlEnabled)
        {
            Abort("通用 SL 已关闭，取消重试流程");
            return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, StatusMessage);
        }

        if (input.IsGlobalGuardHandling)
        {
            return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, "等待全局异常处理完成");
        }

        float dt = input.UnscaledDeltaTime > 0f ? input.UnscaledDeltaTime : 0f;
        string scene = input.ActiveSceneName ?? string.Empty;

        if (State == GeneralSlState.WaitingForRetry)
        {
            if (input.IsRetryBlocked)
            {
                string blockedReason = string.IsNullOrWhiteSpace(input.RetryBlockedReason)
                    ? "当前结算不允许再挑战，已安全取消"
                    : input.RetryBlockedReason;
                Abort(blockedReason);
                return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, StatusMessage);
            }

            if (!input.IsResultScene && input.IsInOutgameHub)
            {
                Abort($"已进入外局界面（{scene}），停止等待再挑战");
                return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, StatusMessage);
            }

            _retryWaitElapsed += dt;
            if (_retryWaitElapsed >= Math.Max(1f, RetryTimeoutSeconds))
            {
                Abort("等待再挑战按钮超时，已安全取消");
                return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, StatusMessage);
            }

            if (!input.IsResultScene || !input.IsRetryButtonReady)
            {
                _retryElapsed = 0f;
                StatusMessage = "已触发战败，等待结算再挑战按钮就绪";
                return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, StatusMessage);
            }

            _retryElapsed += dt;
            float retrySettle = Math.Max(0f, RetrySettleSeconds);
            if (_retryElapsed >= retrySettle)
            {
                GeneralBattleEngineKind engine = _pendingToken.Engine;
                Abort("再挑战按钮已就绪，正在点击再挑战");
                return new GeneralSlFrameOutput(GeneralSlStepCommand.ExecuteClickRetry, engine, false, StatusMessage);
            }

            StatusMessage = $"再挑战按钮已出现，稳定缓冲中 ({_retryElapsed:0.00}/{retrySettle:0.00}s)";
            return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, StatusMessage);
        }

        if (!input.IsTokenAuthorized || !_pendingToken.IsValid)
        {
            Abort("战斗令牌已失效，取消通用 SL 重试");
            return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, StatusMessage);
        }

        bool canFreeze = _pendingToken.Engine == GeneralBattleEngineKind.Exploration;

        if (State == GeneralSlState.WaitingForBattleScene)
        {
            if (input.IsInBattleScene)
            {
                State = GeneralSlState.WaitingForBattleReady;
                _readyElapsed = 0f;

                if (input.IsBattleReady && ReadySettleSeconds <= 0f)
                {
                    return EnterWaitingForRetry();
                }

                StatusMessage = canFreeze
                    ? "已进入战斗，冻结时间等待加载就绪"
                    : "已进入灾厄战斗，等待开战就绪";
                return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, canFreeze, StatusMessage);
            }

            _battleWaitElapsed += dt;
            if (_battleWaitElapsed >= Math.Max(1f, BattleTimeoutSeconds))
            {
                Abort("等待进入战斗场景超时，已安全取消");
                return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, StatusMessage);
            }

            return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, StatusMessage);
        }

        // State == WaitingForBattleReady
        if (!input.IsInBattleScene)
        {
            Abort($"已离开战斗场景（{scene}），取消触发战败");
            return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, StatusMessage);
        }

        _battleWaitElapsed += dt;
        if (_battleWaitElapsed >= Math.Max(1f, BattleTimeoutSeconds))
        {
            Abort("等待战斗加载就绪超时，已安全取消");
            return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, false, StatusMessage);
        }

        if (!input.IsBattleReady)
        {
            _readyElapsed = 0f;
            StatusMessage = canFreeze
                ? "冻结战斗中，等待区域初始化完成"
                : "等待灾厄战斗进入 Running 状态";
            return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, canFreeze, StatusMessage);
        }

        _readyElapsed += dt;
        float readySettle = Math.Max(0f, ReadySettleSeconds);
        if (_readyElapsed >= readySettle)
        {
            return EnterWaitingForRetry();
        }

        StatusMessage = $"战斗已就绪，缓冲等待中 ({_readyElapsed:0.00}/{readySettle:0.00}s)";
        return new GeneralSlFrameOutput(GeneralSlStepCommand.None, null, canFreeze, StatusMessage);
    }

    private GeneralSlFrameOutput EnterWaitingForRetry()
    {
        GeneralBattleEngineKind engine = _pendingToken.Engine;
        State = GeneralSlState.WaitingForRetry;
        _retryWaitElapsed = 0f;
        _retryElapsed = 0f;
        _readyElapsed = 0f;
        StatusMessage = $"战斗已就绪，正在触发 {engine.ToKey()} 战败并等待再挑战";
        return new GeneralSlFrameOutput(GeneralSlStepCommand.ExecuteDefeat, engine, false, StatusMessage);
    }
}

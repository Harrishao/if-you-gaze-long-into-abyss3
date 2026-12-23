namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public enum NetherBattleBeginResult
{
    Activated,
    RejectedDuplicateStage,
    RejectedNonNether,
    RejectedInvalidStage
}

public readonly record struct NetherBattleToken(
    long StagePointer,
    long Generation,
    AbyssMode Mode)
{
    public bool IsValid => StagePointer != 0 && Generation > 0;
}

public sealed class NetherBattleGate
{
    private readonly object _sync = new();
    private long _activeStage;
    private long _generation;
    private AbyssMode _activeMode = AbyssMode.Nether1;
    private NetherBattleToken _authorizedReturnToken;
    private long _defeatInterceptedGeneration;

    public bool IsActive
    {
        get
        {
            lock (_sync)
            {
                return _activeStage != 0;
            }
        }
    }

    public NetherBattleToken CurrentToken
    {
        get
        {
            lock (_sync)
            {
                return _activeStage != 0
                    ? new NetherBattleToken(_activeStage, _generation, _activeMode)
                    : default;
            }
        }
    }

    public NetherBattleBeginResult BeginBattle(
        long stagePointer,
        int questType,
        int stageType,
        out NetherBattleToken token)
    {
        lock (_sync)
        {
            AbyssMode mode;
            if (questType == 110)
            {
                mode = AbyssMode.Nether1;
            }
            else if (questType == 111)
            {
                mode = AbyssMode.Nether2;
            }
            else if (stageType == 4)
            {
                mode = AbyssMode.Nether1;
            }
            else
            {
                InvalidateLocked();
                token = default;
                return NetherBattleBeginResult.RejectedNonNether;
            }

            if (stagePointer == 0)
            {
                InvalidateLocked();
                token = default;
                return NetherBattleBeginResult.RejectedInvalidStage;
            }

            if (stagePointer == _activeStage)
            {
                token = new NetherBattleToken(_activeStage, _generation, _activeMode);
                return NetherBattleBeginResult.RejectedDuplicateStage;
            }

            AdvanceGenerationLocked();
            _activeStage = stagePointer;
            _activeMode = mode;
            _authorizedReturnToken = default;
            _defeatInterceptedGeneration = 0;

            token = new NetherBattleToken(_activeStage, _generation, _activeMode);
            return NetherBattleBeginResult.Activated;
        }
    }

    public bool EndBattle(long stagePointer)
    {
        lock (_sync)
        {
            if (stagePointer == 0 || stagePointer != _activeStage)
            {
                return false;
            }

            InvalidateLocked();
            return true;
        }
    }

    public bool IsCurrent(NetherBattleToken token)
    {
        lock (_sync)
        {
            return IsCurrentLocked(token);
        }
    }

    public bool TryArmReturn(NetherBattleToken token)
    {
        lock (_sync)
        {
            if (!IsCurrentLocked(token))
            {
                return false;
            }

            _authorizedReturnToken = token;
            return true;
        }
    }

    public void CancelReturn()
    {
        lock (_sync)
        {
            _authorizedReturnToken = default;
        }
    }

    public bool IsReturnAuthorized(NetherBattleToken token)
    {
        lock (_sync)
        {
            return token.IsValid &&
                   token.StagePointer == _authorizedReturnToken.StagePointer &&
                   token.Generation == _authorizedReturnToken.Generation &&
                   token.Mode == _authorizedReturnToken.Mode &&
                   IsCurrentLocked(token);
        }
    }

    public bool TryConsumeDefeatInterception()
    {
        lock (_sync)
        {
            if (_activeStage == 0)
            {
                return false;
            }

            if (_defeatInterceptedGeneration == _generation)
            {
                return false;
            }

            _defeatInterceptedGeneration = _generation;
            return true;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            InvalidateLocked();
        }
    }

    private bool IsCurrentLocked(NetherBattleToken token) =>
        token.IsValid &&
        token.StagePointer == _activeStage &&
        token.Generation == _generation &&
        token.Mode == _activeMode;

    private void InvalidateLocked()
    {
        AdvanceGenerationLocked();
        _activeStage = 0;
        _authorizedReturnToken = default;
        _defeatInterceptedGeneration = 0;
    }

    private void AdvanceGenerationLocked()
    {
        _generation = _generation == long.MaxValue ? 1 : _generation + 1;
    }
}

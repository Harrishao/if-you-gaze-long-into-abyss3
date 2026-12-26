namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public sealed class GeneralBattleGate
{
    private readonly object _sync = new();
    private long _activeStage;
    private long _generation;
    private GeneralBattleEngineKind _activeEngine = GeneralBattleEngineKind.Exploration;
    private int _activeQuestType;
    private long _activeQuestId;
    private GeneralBattleToken _authorizedRerollToken;

    public static bool IsEligibleQuest(int questType, int stageType)
    {
        if (questType is 110 or 111)
        {
            return false;
        }

        if (stageType == 4)
        {
            return false;
        }

        if (questType is 0 or 1 or 7 or 9 or 11)
        {
            return false;
        }

        return true;
    }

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

    public GeneralBattleToken CurrentToken
    {
        get
        {
            lock (_sync)
            {
                return _activeStage != 0
                    ? new GeneralBattleToken(_activeStage, _generation, _activeEngine, _activeQuestType, _activeQuestId)
                    : default;
            }
        }
    }

    public GeneralBattleBeginResult BeginBattle(
        long stagePointer,
        GeneralBattleEngineKind engine,
        int questType,
        long questId,
        int stageType,
        out GeneralBattleToken token)
    {
        lock (_sync)
        {
            if (!IsEligibleQuest(questType, stageType))
            {
                InvalidateLocked();
                token = default;
                return GeneralBattleBeginResult.RejectedExcludedQuest;
            }

            if (stagePointer == 0)
            {
                InvalidateLocked();
                token = default;
                return GeneralBattleBeginResult.RejectedInvalidStage;
            }

            if (stagePointer == _activeStage && engine == _activeEngine)
            {
                token = new GeneralBattleToken(_activeStage, _generation, _activeEngine, _activeQuestType, _activeQuestId);
                return GeneralBattleBeginResult.RejectedDuplicateStage;
            }

            AdvanceGenerationLocked();
            _activeStage = stagePointer;
            _activeEngine = engine;
            _activeQuestType = questType;
            _activeQuestId = questId;
            _authorizedRerollToken = default;

            token = new GeneralBattleToken(_activeStage, _generation, _activeEngine, _activeQuestType, _activeQuestId);
            return GeneralBattleBeginResult.Activated;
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

    public bool IsCurrent(GeneralBattleToken token)
    {
        lock (_sync)
        {
            return IsCurrentLocked(token);
        }
    }

    public bool TryArmReroll(GeneralBattleToken token)
    {
        lock (_sync)
        {
            if (!IsCurrentLocked(token))
            {
                return false;
            }

            _authorizedRerollToken = token;
            return true;
        }
    }

    public void CancelReroll()
    {
        lock (_sync)
        {
            _authorizedRerollToken = default;
        }
    }

    public bool IsRerollAuthorized(GeneralBattleToken token)
    {
        lock (_sync)
        {
            return token.IsValid &&
                   token.StagePointer == _authorizedRerollToken.StagePointer &&
                   token.Generation == _authorizedRerollToken.Generation &&
                   token.Engine == _authorizedRerollToken.Engine &&
                   IsCurrentLocked(token);
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            InvalidateLocked();
        }
    }

    private bool IsCurrentLocked(GeneralBattleToken token) =>
        token.IsValid &&
        token.StagePointer == _activeStage &&
        token.Generation == _generation &&
        token.Engine == _activeEngine;

    private void InvalidateLocked()
    {
        AdvanceGenerationLocked();
        _activeStage = 0;
        _activeQuestType = 0;
        _activeQuestId = 0;
        _authorizedRerollToken = default;
    }

    private void AdvanceGenerationLocked()
    {
        _generation = _generation == long.MaxValue ? 1 : _generation + 1;
    }
}

using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public static class AbyssRoutePlanner
{
    public const int TargetTypeHeal = 1;
    public const int TargetTypeDamage = 2;
    public const int TargetTypeErosion = 3;
    public const int TargetTypeErosionHeal = 4;
    public const int TargetTypeNetherGoldUsed = 5;
    public const int TargetTypeTreasureKeyUsed = 6;
    public const int TargetTypeBattle = 8;
    public const int TargetTypeSubNetherGoldRatio = 11;
    public const int TargetTypeToRoulette = 15;
    public const int ContentTypeNetherGold = 165;
    public const int ConservativeBattleGoldGain = 30;
    public const long FullGoldRatioPermille = 1000;

    public const int BaseBattleErosionGain = 5;
    public const int BaseRecoveryCleanseReduction = 30;
    public const double BaseRecoveryHealPercent = 30.0;
    public const int DefaultMaxErosion = AbyssNavHelpers.Nether1MaxErosionPoint;
    public const int DefaultMaxSearchSteps = 500_000;
    private const double RiskTieTolerance = 1e-9;

    private static readonly AbyssEventOptionSnapshot[] CanonicalTreasureOptions =
    {
        new()
        {
            PartId = -1,
            SlotIndex = 0,
            SelectText = "使用钥匙开启",
            TargetType1 = TargetTypeTreasureKeyUsed,
            Param1 = 1,
            IsSelectable = true
        },
        new()
        {
            PartId = -2,
            SlotIndex = 1,
            SelectText = "承受伤害开启",
            TargetType1 = TargetTypeDamage,
            Param1 = 800,
            IsSelectable = true
        },
        new()
        {
            PartId = -3,
            SlotIndex = 2,
            SelectText = "承受侵蚀开启",
            TargetType1 = TargetTypeErosion,
            Param1 = 80,
            IsSelectable = true
        }
    };

    private sealed class SearchContext
    {
        public AbyssMode Mode { get; init; }
        public AbyssSlRulesDocument? SlRules { get; init; }
        public Dictionary<string, AbyssMapNodeSnapshot> NodeByKey { get; init; } = new(StringComparer.Ordinal);
        public Dictionary<int, List<SlConditionNode>> ShopLeavesByFloor { get; } = new();
        public int RequiredAliveCount { get; init; }
        public int? MaxErosion { get; init; }
        public int Multiplier { get; init; }
        public int RiseDelta { get; init; }
        public int FallDelta { get; init; }
        public int BattleErosionGain { get; init; }
        public int CleanseReduction { get; init; }
        public int MaxSteps { get; init; }
        public int Steps { get; set; }
        public bool HitStepLimit { get; set; }
        public List<string> PathKeys { get; } = new();
        public List<AbyssNodeChoicePlan> Choices { get; } = new();
        public HashSet<string> Visited { get; } = new(StringComparer.Ordinal);
        public CandidateResult? Best { get; set; }
    }

    private sealed class CandidateResult
    {
        public int StrongScore { get; init; }
        public int NormalScore { get; init; }
        public int StrongEnemyCount { get; init; }
        public int NormalBattleCount { get; init; }
        public int ShopMatchedBuyCount { get; init; }
        public int KeyedTreasureCount { get; init; }
        public int AltarFullSpendCount { get; init; }
        public int EndErosion { get; init; }
        public int EndAliveCount { get; init; }
        public double? EndMinAliveHp { get; init; }
        public double PathRisk { get; init; }
        public int FirstFloorPosition { get; init; }
        public List<string> PathNodeKeys { get; init; } = new();
        public List<AbyssNodeChoicePlan> NodeChoices { get; init; } = new();
    }

    private struct BranchState
    {
        public double[] Hps;
        public int Erosion;
        public int? RemainingGold;
        public int RemainingKeys;
        public int StrongScore;
        public int NormalScore;
        public int StrongEnemyCount;
        public int NormalBattleCount;
        public int ShopMatchedBuyCount;
        public int KeyedTreasureCount;
        public int AltarFullSpendCount;
        public double MaxPreBattleRisk;
        public bool HasBattle;
    }

    public static AbyssRoutePlan Plan(
        AbyssMapSnapshot? snapshot,
        AbyssSlRulesDocument? slRules = null,
        int maxSearchSteps = DefaultMaxSearchSteps)
    {
        if (snapshot == null || !snapshot.Available)
        {
            return Infeasible(
                snapshot?.Mode ?? AbyssMode.Nether1,
                available: false,
                snapshot?.Error ?? "地图数据不可用");
        }

        if (!TryValidateTelemetry(
                snapshot.Telemetry,
                snapshot.Mode,
                out double[] initialHps,
                out int initialErosion,
                out int? maxErosion,
                out int requiredAlive,
                out string? validationError))
        {
            return Infeasible(snapshot.Mode, available: true, validationError ?? "无法读取实时遥测数据");
        }

        AbyssTelemetrySnapshot telemetry = snapshot.Telemetry!;
        int multiplier = AbyssNavHelpers.ComputeEffectiveMultiplier(telemetry);

        var nodeByKey = new Dictionary<string, AbyssMapNodeSnapshot>(StringComparer.Ordinal);
        AbyssMapNodeSnapshot? currentNode = null;
        for (int i = 0; i < snapshot.Nodes.Count; i++)
        {
            AbyssMapNodeSnapshot node = snapshot.Nodes[i];
            if (node == null || string.IsNullOrEmpty(node.NodeKey))
            {
                continue;
            }

            nodeByKey[node.NodeKey] = node;
            if (currentNode == null && !string.IsNullOrEmpty(snapshot.CurrentNodeKey) &&
                string.Equals(node.NodeKey, snapshot.CurrentNodeKey, StringComparison.Ordinal))
            {
                currentNode = node;
            }
        }

        if (currentNode == null)
        {
            for (int i = 0; i < snapshot.Nodes.Count; i++)
            {
                if (snapshot.Nodes[i]?.IsCurrent == true)
                {
                    currentNode = snapshot.Nodes[i];
                    break;
                }
            }
        }

        if (currentNode == null)
        {
            return Infeasible(snapshot.Mode, available: true, "无法定位当前所在节点", multiplier);
        }

        (int riseDelta, int fallDelta) = AbyssNavHelpers.ResolveErosionDeltas(telemetry);

        var ctx = new SearchContext
        {
            Mode = snapshot.Mode,
            SlRules = slRules,
            NodeByKey = nodeByKey,
            RequiredAliveCount = requiredAlive,
            MaxErosion = maxErosion,
            Multiplier = multiplier,
            RiseDelta = riseDelta,
            FallDelta = fallDelta,
            BattleErosionGain = Math.Max(0, BaseBattleErosionGain + riseDelta),
            CleanseReduction = Math.Max(0, BaseRecoveryCleanseReduction + fallDelta),
            MaxSteps = Math.Max(1, maxSearchSteps)
        };

        for (int i = 0; i < snapshot.VisitedNodeKeys.Count; i++)
        {
            string key = snapshot.VisitedNodeKeys[i];
            if (!string.IsNullOrEmpty(key))
            {
                ctx.Visited.Add(key);
            }
        }

        ctx.Visited.Add(currentNode.NodeKey);
        ctx.PathKeys.Add(currentNode.NodeKey);

        List<AbyssMapNodeSnapshot> rootChildren = CollectForwardChildren(ctx, currentNode, requireUnlocked: true);
        if (rootChildren.Count == 0)
        {
            return Infeasible(snapshot.Mode, available: true, "当前楼层无可推进节点", multiplier);
        }

        var rootState = new BranchState
        {
            Hps = initialHps,
            Erosion = initialErosion,
            RemainingGold = telemetry.NetherGold,
            RemainingKeys = Math.Max(0, telemetry.TreasureKey ?? 0)
        };

        for (int i = 0; i < rootChildren.Count; i++)
        {
            ExpandNode(ctx, rootChildren[i], rootState, rootChildren[i].FloorPosition);
            if (ctx.HitStepLimit)
            {
                break;
            }
        }

        if (ctx.Best == null)
        {
            var infeasible = Infeasible(snapshot.Mode, available: true, "未找到满足生存和资源条件的完整路线", multiplier);
            if (ctx.HitStepLimit)
            {
                infeasible.Diagnostics.Add("搜索步骤达到上限，未找到完整安全路径");
            }
            return infeasible;
        }

        CandidateResult best = ctx.Best;
        var plan = new AbyssRoutePlan
        {
            Available = true,
            Mode = snapshot.Mode,
            IsFeasible = true,
            StrongScore = best.StrongScore,
            NormalScore = best.NormalScore,
            StrongEnemyCount = best.StrongEnemyCount,
            NormalBattleCount = best.NormalBattleCount,
            ShopMatchedBuyCount = best.ShopMatchedBuyCount,
            KeyedTreasureCount = best.KeyedTreasureCount,
            AltarFullSpendCount = best.AltarFullSpendCount,
            EffectiveMultiplier = multiplier,
            EndErosion = best.EndErosion,
            EndAliveCount = best.EndAliveCount,
            EndMinAliveHp = best.EndMinAliveHp,
            PathRisk = best.PathRisk,
            PathNodeKeys = best.PathNodeKeys,
            NodeChoices = best.NodeChoices
        };

        if (ctx.HitStepLimit)
        {
            plan.Diagnostics.Add("搜索步骤达到上限，返回当前最优可行路径");
        }

        return plan;
    }

    public static string? PickFallbackRecoveryChoice(
        AbyssTelemetrySnapshot? telemetry,
        AbyssMode mode = AbyssMode.Nether1)
    {
        if (!TryValidateTelemetry(telemetry, mode, out double[] hps, out int erosion, out int? maxErosion, out int requiredAlive, out _))
        {
            return null;
        }

        (_, int fallDelta) = AbyssNavHelpers.ResolveErosionDeltas(telemetry);
        int cleanseReduction = Math.Max(0, BaseRecoveryCleanseReduction + fallDelta);

        var restHps = (double[])hps.Clone();
        SoftBarrierRisk.ApplyUniformHpDeltaPercent(restHps, BaseRecoveryHealPercent);
        double restRisk = SoftBarrierRisk.ComputeRisk(restHps, erosion, requiredAlive, maxErosion);

        int cleanseErosion = Math.Max(0, erosion - cleanseReduction);
        double cleanseRisk = SoftBarrierRisk.ComputeRisk(hps, cleanseErosion, requiredAlive, maxErosion);

        if (double.IsPositiveInfinity(restRisk) && double.IsPositiveInfinity(cleanseRisk))
        {
            return null;
        }

        return cleanseRisk < restRisk ? "cleanse" : "rest";
    }

    public static AbyssEventOptionSnapshot? PickFallbackEventOption(
        IReadOnlyList<AbyssEventOptionSnapshot>? options,
        AbyssTelemetrySnapshot? telemetry,
        AbyssMode mode = AbyssMode.Nether1)
    {
        if (options == null || options.Count == 0)
        {
            return null;
        }

        if (!TryValidateTelemetry(telemetry, mode, out double[] hps, out int erosion, out int? maxErosion, out int requiredAlive, out _))
        {
            return null;
        }

        (int riseDelta, int fallDelta) = AbyssNavHelpers.ResolveErosionDeltas(telemetry);
        int battleGain = Math.Max(0, BaseBattleErosionGain + riseDelta);
        int? gold = telemetry!.NetherGold;
        int keys = Math.Max(0, telemetry.TreasureKey ?? 0);

        bool isAltarEvent = IsAltarEvent(options);
        AbyssEventOptionSnapshot? bestBattle = null;
        double bestBattleRisk = double.PositiveInfinity;
        AbyssEventOptionSnapshot? bestLeave = null;
        double bestLeaveRisk = double.PositiveInfinity;
        AbyssEventOptionSnapshot? bestFullSpend = null;
        double bestFullSpendRisk = double.PositiveInfinity;
        AbyssEventOptionSnapshot? bestOther = null;
        double bestOtherRisk = double.PositiveInfinity;

        for (int i = 0; i < options.Count; i++)
        {
            AbyssEventOptionSnapshot opt = options[i];
            if (opt == null || !opt.IsSelectable)
            {
                continue;
            }

            if (IsRouletteOption(opt) || IsPartialAltarSpendOption(opt))
            {
                continue;
            }

            bool isFullAltarSpend = IsFullAltarSpendOption(opt);
            bool isAltarLeave = isAltarEvent && !HasTargetType(opt, TargetTypeSubNetherGoldRatio);

            if (!TryApplyOptionEffects(
                    opt,
                    hps,
                    erosion,
                    gold,
                    keys,
                    maxErosion,
                    requiredAlive,
                    riseDelta,
                    fallDelta,
                    battleGain,
                    out double[] nextHps,
                    out int nextErosion,
                    out _,
                    out _,
                    out bool triggeredBattle,
                    out _))
            {
                continue;
            }

            double risk = SoftBarrierRisk.ComputeRisk(nextHps, nextErosion, requiredAlive, maxErosion);
            if (triggeredBattle)
            {
                if (risk < bestBattleRisk)
                {
                    bestBattleRisk = risk;
                    bestBattle = opt;
                }
            }
            else if (isAltarLeave)
            {
                if (risk < bestLeaveRisk)
                {
                    bestLeaveRisk = risk;
                    bestLeave = opt;
                }
            }
            else if (isFullAltarSpend)
            {
                if (risk < bestFullSpendRisk)
                {
                    bestFullSpendRisk = risk;
                    bestFullSpend = opt;
                }
            }
            else
            {
                if (risk < bestOtherRisk)
                {
                    bestOtherRisk = risk;
                    bestOther = opt;
                }
            }
        }

        return bestBattle ?? bestLeave ?? bestOther ?? bestFullSpend;
    }

    public static AbyssEventOptionSnapshot? PickFallbackTreasureOption(
        IReadOnlyList<AbyssEventOptionSnapshot>? options,
        AbyssTelemetrySnapshot? telemetry,
        AbyssMode mode = AbyssMode.Nether1)
    {
        if (options == null || options.Count == 0)
        {
            return null;
        }

        if (!TryValidateTelemetry(telemetry, mode, out double[] hps, out int erosion, out int? maxErosion, out int requiredAlive, out _))
        {
            return null;
        }

        (int riseDelta, int fallDelta) = AbyssNavHelpers.ResolveErosionDeltas(telemetry);
        int battleGain = Math.Max(0, BaseBattleErosionGain + riseDelta);
        int? gold = telemetry!.NetherGold;
        int keys = Math.Max(0, telemetry.TreasureKey ?? 0);

        AbyssEventOptionSnapshot? bestKey = null;
        double bestKeyRisk = double.PositiveInfinity;
        AbyssEventOptionSnapshot? bestOther = null;
        double bestOtherRisk = double.PositiveInfinity;

        for (int i = 0; i < options.Count; i++)
        {
            AbyssEventOptionSnapshot opt = options[i];
            if (opt == null || !opt.IsSelectable)
            {
                continue;
            }

            bool usesKey = HasTargetType(opt, TargetTypeTreasureKeyUsed);
            if (!TryApplyOptionEffects(
                    opt,
                    hps,
                    erosion,
                    gold,
                    keys,
                    maxErosion,
                    requiredAlive,
                    riseDelta,
                    fallDelta,
                    battleGain,
                    out double[] nextHps,
                    out int nextErosion,
                    out _,
                    out _,
                    out _,
                    out _))
            {
                continue;
            }

            double risk = SoftBarrierRisk.ComputeRisk(nextHps, nextErosion, requiredAlive, maxErosion);
            if (usesKey)
            {
                if (risk < bestKeyRisk)
                {
                    bestKeyRisk = risk;
                    bestKey = opt;
                }
            }
            else if (risk < bestOtherRisk)
            {
                bestOtherRisk = risk;
                bestOther = opt;
            }
        }

        return bestKey ?? bestOther;
    }

    public static AbyssContinueTicketDecision EvaluateContinueTicketPolicy(
        int? currentFloor,
        int tripleTicketStartFloor,
        bool enableSmartTripleTicket,
        int? targetFloorLimit,
        bool? canNetherBoost,
        int? availablePlayCount,
        AbyssMode mode = AbyssMode.Nether1)
    {
        if (targetFloorLimit.HasValue && targetFloorLimit.Value > 0 &&
            currentFloor.HasValue && currentFloor.Value >= targetFloorLimit.Value)
        {
            return AbyssContinueTicketDecision.Pause(
                AbyssNavState.PausedTargetFloorReached,
                $"已达到目标楼层 {targetFloorLimit.Value}（当前第 {currentFloor.Value} 层）");
        }

        // A first-entry boost popup can precede the map and its floor telemetry.
        bool checkStartFloor = enableSmartTripleTicket && mode == AbyssMode.Nether1;
        if (!currentFloor.HasValue && (checkStartFloor || targetFloorLimit is > 0))
        {
            return AbyssContinueTicketDecision.Pause(
                AbyssNavState.PausedError,
                "无法读取当前楼层");
        }

        int playCount = availablePlayCount ?? 0;

        if (!enableSmartTripleTicket || (checkStartFloor && currentFloor < tripleTicketStartFloor))
        {
            string reason = enableSmartTripleTicket
                ? $"第 {currentFloor} 层低于多倍起始层 {tripleTicketStartFloor}，使用 1 张票推进"
                : "智能三倍票已关闭，使用 1 张票推进";
            return playCount >= 1
                ? AbyssContinueTicketDecision.Proceed(1, reason)
                : AbyssContinueTicketDecision.Pause(AbyssNavState.PausedOutOfTickets, "门票/免费次数不足 1 张，已待机");
        }

        if (canNetherBoost == null)
        {
            return AbyssContinueTicketDecision.Pause(
                AbyssNavState.PausedError,
                "无法读取今日多倍票可用状态");
        }

        if (canNetherBoost == false)
        {
            return AbyssContinueTicketDecision.Pause(
                AbyssNavState.PausedWaitingBoost,
                "今日多倍票已用完，等待刷新");
        }

        if (playCount < 3)
        {
            return AbyssContinueTicketDecision.Pause(
                AbyssNavState.PausedOutOfTickets,
                "门票/免费次数不足 3 张，已待机");
        }

        string location = currentFloor.HasValue ? $"第 {currentFloor} 层" : "第二深渊";
        return AbyssContinueTicketDecision.Proceed(3, $"{location}满足智能三倍票条件，使用 3 张票推进");
    }

    public static bool HasTargetType(AbyssEventOptionSnapshot opt, int targetType) =>
        opt.TargetType1 == targetType || opt.TargetType2 == targetType || opt.TargetType3 == targetType;

    public static bool IsRouletteOption(AbyssEventOptionSnapshot opt) =>
        opt.IsRoulette || HasTargetType(opt, TargetTypeToRoulette);

    public static bool TryGetSubNetherGoldRatio(AbyssEventOptionSnapshot opt, out long ratioPermille)
    {
        if (opt.TargetType1 == TargetTypeSubNetherGoldRatio)
        {
            ratioPermille = opt.Param1;
            return true;
        }

        if (opt.TargetType2 == TargetTypeSubNetherGoldRatio)
        {
            ratioPermille = opt.Param2;
            return true;
        }

        if (opt.TargetType3 == TargetTypeSubNetherGoldRatio)
        {
            ratioPermille = opt.Param3;
            return true;
        }

        ratioPermille = 0;
        return false;
    }

    public static bool IsFullAltarSpendOption(AbyssEventOptionSnapshot opt) =>
        TryGetSubNetherGoldRatio(opt, out long ratio) && ratio >= FullGoldRatioPermille;

    public static bool IsPartialAltarSpendOption(AbyssEventOptionSnapshot opt) =>
        TryGetSubNetherGoldRatio(opt, out long ratio) && ratio > 0 && ratio < FullGoldRatioPermille;

    private static bool IsAltarEvent(IReadOnlyList<AbyssEventOptionSnapshot> options)
    {
        for (int i = 0; i < options.Count; i++)
        {
            AbyssEventOptionSnapshot? opt = options[i];
            if (opt != null && HasTargetType(opt, TargetTypeSubNetherGoldRatio))
            {
                return true;
            }
        }

        return false;
    }

    private static void ExpandNode(
        SearchContext ctx,
        AbyssMapNodeSnapshot node,
        BranchState state,
        int firstFloorPosition)
    {
        if (ctx.Steps++ >= ctx.MaxSteps)
        {
            ctx.HitStepLimit = true;
            return;
        }

        ctx.Visited.Add(node.NodeKey);
        ctx.PathKeys.Add(node.NodeKey);

        switch (node.NodeType)
        {
            case AbyssNodeType.Recovery:
            {
                // Branch A: rest (+30% HP to alive members).
                var restHps = (double[])state.Hps.Clone();
                SoftBarrierRisk.ApplyUniformHpDeltaPercent(restHps, BaseRecoveryHealPercent);
                if (!SoftBarrierRisk.IsStatePruned(restHps, state.Erosion, ctx.RequiredAliveCount, ctx.MaxErosion))
                {
                    BranchState next = state;
                    next.Hps = restHps;
                    double risk = SoftBarrierRisk.ComputeRisk(next.Hps, next.Erosion, ctx.RequiredAliveCount, ctx.MaxErosion);
                    PushChoiceAndContinue(ctx, node, next, firstFloorPosition, new AbyssNodeChoicePlan
                    {
                        NodeKey = node.NodeKey,
                        NodeType = node.NodeType,
                        ChosenKind = "rest",
                        Reason = $"全员存活回复 +{(int)BaseRecoveryHealPercent}% HP",
                        ProjectedErosion = next.Erosion,
                        ProjectedAliveCount = CountAlive(next.Hps),
                        ProjectedRisk = risk
                    });
                }

                // Branch B: cleanse (reduce erosion by max(0, 30 + fallDelta)).
                if (!ctx.HitStepLimit)
                {
                    int cleanseErosion = Math.Max(0, state.Erosion - ctx.CleanseReduction);
                    if (!SoftBarrierRisk.IsStatePruned(state.Hps, cleanseErosion, ctx.RequiredAliveCount, ctx.MaxErosion))
                    {
                        BranchState next = state;
                        next.Hps = (double[])state.Hps.Clone();
                        next.Erosion = cleanseErosion;
                        double risk = SoftBarrierRisk.ComputeRisk(next.Hps, next.Erosion, ctx.RequiredAliveCount, ctx.MaxErosion);
                        PushChoiceAndContinue(ctx, node, next, firstFloorPosition, new AbyssNodeChoicePlan
                        {
                            NodeKey = node.NodeKey,
                            NodeType = node.NodeType,
                            ChosenKind = "cleanse",
                            Reason = $"净化侵蚀 -{ctx.CleanseReduction}",
                            ProjectedErosion = next.Erosion,
                            ProjectedAliveCount = CountAlive(next.Hps),
                            ProjectedRisk = risk
                        });
                    }
                }
                break;
            }

            case AbyssNodeType.Event:
            {
                if (node.EventOptions == null || node.EventOptions.Count == 0)
                {
                    PassThroughNode(ctx, node, state, firstFloorPosition, "pass", "无事件选项数据，直接通过");
                    break;
                }

                for (int i = 0; i < node.EventOptions.Count; i++)
                {
                    AbyssEventOptionSnapshot opt = node.EventOptions[i];
                    if (opt == null)
                    {
                        continue;
                    }

                    if (IsRouletteOption(opt) || IsPartialAltarSpendOption(opt))
                    {
                        continue;
                    }

                    bool isFullAltarSpend = IsFullAltarSpendOption(opt);
                    if (isFullAltarSpend)
                    {
                        bool canSpend = state.RemainingGold.HasValue
                            ? state.RemainingGold.Value >= 1
                            : opt.IsSelectable;
                        if (!canSpend)
                        {
                            continue;
                        }
                    }
                    else if (!opt.IsSelectable)
                    {
                        continue;
                    }

                    if (!TryApplyOptionEffects(
                            opt,
                            state.Hps,
                            state.Erosion,
                            state.RemainingGold,
                            state.RemainingKeys,
                            ctx.MaxErosion,
                            ctx.RequiredAliveCount,
                            ctx.RiseDelta,
                            ctx.FallDelta,
                            ctx.BattleErosionGain,
                            out double[] nextHps,
                            out int nextErosion,
                            out int? nextGold,
                            out int nextKeys,
                            out bool triggeredBattle,
                            out double preBattleRisk))
                    {
                        continue;
                    }

                    BranchState next = state;
                    next.Hps = nextHps;
                    next.Erosion = nextErosion;
                    next.RemainingGold = nextGold;
                    next.RemainingKeys = nextKeys;
                    if (isFullAltarSpend)
                    {
                        next.AltarFullSpendCount += 1;
                    }
                    if (triggeredBattle)
                    {
                        next.HasBattle = true;
                        if (preBattleRisk > next.MaxPreBattleRisk)
                        {
                            next.MaxPreBattleRisk = preBattleRisk;
                        }
                        next.StrongEnemyCount += 1;
                        next.StrongScore += ctx.Multiplier;
                    }

                    double risk = SoftBarrierRisk.ComputeRisk(next.Hps, next.Erosion, ctx.RequiredAliveCount, ctx.MaxErosion);
                    PushChoiceAndContinue(ctx, node, next, firstFloorPosition, new AbyssNodeChoicePlan
                    {
                        NodeKey = node.NodeKey,
                        NodeType = node.NodeType,
                        ChosenKind = "event_option",
                        OptionPartId = opt.PartId,
                        OptionSlotIndex = opt.SlotIndex,
                        Reason = BuildOptionReason(opt, triggeredBattle, isFullAltarSpend),
                        ProjectedErosion = next.Erosion,
                        ProjectedAliveCount = CountAlive(next.Hps),
                        ProjectedRisk = risk
                    });

                    if (ctx.HitStepLimit)
                    {
                        break;
                    }
                }
                break;
            }

            case AbyssNodeType.Treasure:
            {
                IReadOnlyList<AbyssEventOptionSnapshot> options =
                    node.EventOptions != null && node.EventOptions.Count > 0
                        ? node.EventOptions
                        : CanonicalTreasureOptions;

                for (int i = 0; i < options.Count; i++)
                {
                    AbyssEventOptionSnapshot opt = options[i];
                    if (opt == null || !opt.IsSelectable)
                    {
                        continue;
                    }

                    bool usesKey = HasTargetType(opt, TargetTypeTreasureKeyUsed);
                    if (!TryApplyOptionEffects(
                            opt,
                            state.Hps,
                            state.Erosion,
                            state.RemainingGold,
                            state.RemainingKeys,
                            ctx.MaxErosion,
                            ctx.RequiredAliveCount,
                            ctx.RiseDelta,
                            ctx.FallDelta,
                            ctx.BattleErosionGain,
                            out double[] nextHps,
                            out int nextErosion,
                            out int? nextGold,
                            out int nextKeys,
                            out bool triggeredBattle,
                            out double preBattleRisk))
                    {
                        continue;
                    }

                    BranchState next = state;
                    next.Hps = nextHps;
                    next.Erosion = nextErosion;
                    next.RemainingGold = nextGold;
                    next.RemainingKeys = nextKeys;
                    if (triggeredBattle)
                    {
                        next.HasBattle = true;
                        if (preBattleRisk > next.MaxPreBattleRisk)
                        {
                            next.MaxPreBattleRisk = preBattleRisk;
                        }
                        next.StrongEnemyCount += 1;
                        next.StrongScore += ctx.Multiplier;
                    }

                    string chosenKind;
                    string reason;
                    if (usesKey)
                    {
                        next.KeyedTreasureCount += 1;
                        next.NormalScore += 1;
                        chosenKind = "treasure_key";
                        reason = "使用钥匙开启宝箱 (+1 普通分)";
                    }
                    else if (HasTargetType(opt, TargetTypeDamage))
                    {
                        chosenKind = "treasure_hp";
                        reason = "承受伤害开启宝箱 (0 普通分)";
                    }
                    else if (HasTargetType(opt, TargetTypeErosion))
                    {
                        chosenKind = "treasure_erosion";
                        reason = "承受侵蚀开启宝箱 (0 普通分)";
                    }
                    else
                    {
                        chosenKind = "event_option";
                        reason = BuildOptionReason(opt, triggeredBattle);
                    }

                    double risk = SoftBarrierRisk.ComputeRisk(next.Hps, next.Erosion, ctx.RequiredAliveCount, ctx.MaxErosion);
                    PushChoiceAndContinue(ctx, node, next, firstFloorPosition, new AbyssNodeChoicePlan
                    {
                        NodeKey = node.NodeKey,
                        NodeType = node.NodeType,
                        ChosenKind = chosenKind,
                        OptionPartId = opt.PartId,
                        OptionSlotIndex = opt.SlotIndex,
                        Reason = reason,
                        ProjectedErosion = next.Erosion,
                        ProjectedAliveCount = CountAlive(next.Hps),
                        ProjectedRisk = risk
                    });

                    if (ctx.HitStepLimit)
                    {
                        break;
                    }
                }
                break;
            }

            case AbyssNodeType.Shop:
            {
                if (ctx.Multiplier <= 1)
                {
                    PassThroughNode(ctx, node, state, firstFloorPosition, "pass", "非多倍票模式跳过商店购物");
                    break;
                }

                BranchState next = state;
                var purchaseIds = new List<long>();
                string reason = "无匹配可购商品";

                if (state.RemainingGold.HasValue && node.ShopItems != null && node.ShopItems.Count > 0)
                {
                    List<SlConditionNode> leaves = GetShopLeaves(ctx, node.FloorLevel);
                    List<AbyssShopItemSnapshot> purchased = SlShopTargetMatcher.SelectShopPurchases(
                        node.ShopItems,
                        leaves,
                        state.RemainingGold.Value,
                        out int remainingGold);

                    next.RemainingGold = remainingGold;
                    if (purchased.Count > 0)
                    {
                        for (int i = 0; i < purchased.Count; i++)
                        {
                            purchaseIds.Add(purchased[i].ShopContentId);
                        }
                        next.ShopMatchedBuyCount += purchased.Count;
                        next.StrongScore += purchased.Count;
                        reason = $"计划购买 {purchased.Count} 件 SL 命中商品 (+{purchased.Count} 强敌分)";
                    }
                }

                double risk = SoftBarrierRisk.ComputeRisk(next.Hps, next.Erosion, ctx.RequiredAliveCount, ctx.MaxErosion);
                PushChoiceAndContinue(ctx, node, next, firstFloorPosition, new AbyssNodeChoicePlan
                {
                    NodeKey = node.NodeKey,
                    NodeType = node.NodeType,
                    ChosenKind = "shop",
                    ShopPurchaseIds = purchaseIds,
                    Reason = reason,
                    ProjectedErosion = next.Erosion,
                    ProjectedAliveCount = CountAlive(next.Hps),
                    ProjectedRisk = risk
                });
                break;
            }

            case AbyssNodeType.Battle:
            case AbyssNodeType.BattleMiniBoss:
            case AbyssNodeType.BattleBoss:
            {
                double preBattleRisk = SoftBarrierRisk.ComputeRisk(state.Hps, state.Erosion, ctx.RequiredAliveCount, ctx.MaxErosion);
                int nextErosion = state.Erosion + ctx.BattleErosionGain;
                if (!SoftBarrierRisk.IsStatePruned(state.Hps, nextErosion, ctx.RequiredAliveCount, ctx.MaxErosion))
                {
                    BranchState next = state;
                    next.Erosion = nextErosion;
                    if (next.RemainingGold.HasValue)
                    {
                        next.RemainingGold = next.RemainingGold.Value + ConservativeBattleGoldGain;
                    }
                    next.HasBattle = true;
                    if (preBattleRisk > next.MaxPreBattleRisk)
                    {
                        next.MaxPreBattleRisk = preBattleRisk;
                    }

                    bool isStrong = node.NodeType is AbyssNodeType.BattleMiniBoss or AbyssNodeType.BattleBoss;
                    if (isStrong)
                    {
                        next.StrongEnemyCount += 1;
                        next.StrongScore += ctx.Multiplier;
                    }
                    else
                    {
                        next.NormalBattleCount += 1;
                        next.NormalScore += ctx.Multiplier;
                    }

                    double postRisk = SoftBarrierRisk.ComputeRisk(next.Hps, next.Erosion, ctx.RequiredAliveCount, ctx.MaxErosion);
                    PushChoiceAndContinue(ctx, node, next, firstFloorPosition, new AbyssNodeChoicePlan
                    {
                        NodeKey = node.NodeKey,
                        NodeType = node.NodeType,
                        ChosenKind = "battle",
                        Reason = isStrong
                            ? $"强敌战 (+{ctx.Multiplier} 强敌分, 侵蚀 +{ctx.BattleErosionGain})"
                            : $"普通战 (+{ctx.Multiplier} 普通分, 侵蚀 +{ctx.BattleErosionGain})",
                        ProjectedErosion = next.Erosion,
                        ProjectedAliveCount = CountAlive(next.Hps),
                        ProjectedRisk = postRisk
                    });
                }
                break;
            }

            default:
                PassThroughNode(ctx, node, state, firstFloorPosition, "pass", "安全通过");
                break;
        }

        ctx.PathKeys.RemoveAt(ctx.PathKeys.Count - 1);
        ctx.Visited.Remove(node.NodeKey);
    }

    private static void PassThroughNode(
        SearchContext ctx,
        AbyssMapNodeSnapshot node,
        BranchState state,
        int firstFloorPosition,
        string chosenKind,
        string reason)
    {
        double risk = SoftBarrierRisk.ComputeRisk(state.Hps, state.Erosion, ctx.RequiredAliveCount, ctx.MaxErosion);
        PushChoiceAndContinue(ctx, node, state, firstFloorPosition, new AbyssNodeChoicePlan
        {
            NodeKey = node.NodeKey,
            NodeType = node.NodeType,
            ChosenKind = chosenKind,
            Reason = reason,
            ProjectedErosion = state.Erosion,
            ProjectedAliveCount = CountAlive(state.Hps),
            ProjectedRisk = risk
        });
    }

    private static void PushChoiceAndContinue(
        SearchContext ctx,
        AbyssMapNodeSnapshot node,
        BranchState nextState,
        int firstFloorPosition,
        AbyssNodeChoicePlan choice)
    {
        ctx.Choices.Add(choice);

        List<AbyssMapNodeSnapshot> children = CollectForwardChildren(ctx, node, requireUnlocked: false);
        if (children.Count == 0)
        {
            EvaluateTerminalCandidate(ctx, nextState, firstFloorPosition);
        }
        else
        {
            for (int i = 0; i < children.Count; i++)
            {
                ExpandNode(ctx, children[i], nextState, firstFloorPosition);
                if (ctx.HitStepLimit)
                {
                    break;
                }
            }
        }

        ctx.Choices.RemoveAt(ctx.Choices.Count - 1);
    }

    private static void EvaluateTerminalCandidate(SearchContext ctx, BranchState state, int firstFloorPosition)
    {
        double endRisk = SoftBarrierRisk.ComputeRisk(state.Hps, state.Erosion, ctx.RequiredAliveCount, ctx.MaxErosion);
        if (double.IsPositiveInfinity(endRisk))
        {
            return;
        }

        double pathRisk = SoftBarrierRisk.ComputePathRisk(endRisk, state.MaxPreBattleRisk, state.HasBattle);
        var candidate = new CandidateResult
        {
            StrongScore = state.StrongScore,
            NormalScore = state.NormalScore,
            StrongEnemyCount = state.StrongEnemyCount,
            NormalBattleCount = state.NormalBattleCount,
            ShopMatchedBuyCount = state.ShopMatchedBuyCount,
            KeyedTreasureCount = state.KeyedTreasureCount,
            AltarFullSpendCount = state.AltarFullSpendCount,
            EndErosion = state.Erosion,
            EndAliveCount = CountAlive(state.Hps),
            EndMinAliveHp = MinAliveHp(state.Hps),
            PathRisk = pathRisk,
            FirstFloorPosition = firstFloorPosition,
            PathNodeKeys = new List<string>(ctx.PathKeys),
            NodeChoices = new List<AbyssNodeChoicePlan>(ctx.Choices)
        };

        if (ctx.Best == null || IsBetterCandidate(candidate, ctx.Best))
        {
            ctx.Best = candidate;
        }
    }

    private static bool IsBetterCandidate(CandidateResult a, CandidateResult b)
    {
        if (a.StrongScore != b.StrongScore)
        {
            return a.StrongScore > b.StrongScore;
        }

        if (a.NormalScore != b.NormalScore)
        {
            return a.NormalScore > b.NormalScore;
        }

        if (a.AltarFullSpendCount != b.AltarFullSpendCount)
        {
            return a.AltarFullSpendCount > b.AltarFullSpendCount;
        }

        double riskDiff = a.PathRisk - b.PathRisk;
        if (Math.Abs(riskDiff) > RiskTieTolerance)
        {
            return riskDiff < 0.0;
        }

        if (a.EndErosion != b.EndErosion)
        {
            return a.EndErosion < b.EndErosion;
        }

        if (a.FirstFloorPosition != b.FirstFloorPosition)
        {
            return a.FirstFloorPosition < b.FirstFloorPosition;
        }

        int minLen = Math.Min(a.PathNodeKeys.Count, b.PathNodeKeys.Count);
        for (int i = 0; i < minLen; i++)
        {
            int cmp = string.CompareOrdinal(a.PathNodeKeys[i], b.PathNodeKeys[i]);
            if (cmp != 0)
            {
                return cmp < 0;
            }
        }

        return a.PathNodeKeys.Count < b.PathNodeKeys.Count;
    }

    private static List<AbyssMapNodeSnapshot> CollectForwardChildren(
        SearchContext ctx,
        AbyssMapNodeSnapshot node,
        bool requireUnlocked)
    {
        var children = new List<AbyssMapNodeSnapshot>();
        if (node.NextKeys == null || node.NextKeys.Count == 0)
        {
            return children;
        }

        for (int i = 0; i < node.NextKeys.Count; i++)
        {
            string nextKey = node.NextKeys[i];
            if (string.IsNullOrEmpty(nextKey) || ctx.Visited.Contains(nextKey))
            {
                continue;
            }

            if (!ctx.NodeByKey.TryGetValue(nextKey, out AbyssMapNodeSnapshot? child))
            {
                continue;
            }

            if (requireUnlocked && !child.IsUnlocked)
            {
                continue;
            }

            if (child.FloorLevel < node.FloorLevel)
            {
                continue;
            }

            children.Add(child);
        }

        return children;
    }

    private static List<SlConditionNode> GetShopLeaves(SearchContext ctx, int floorLevel)
    {
        if (!ctx.ShopLeavesByFloor.TryGetValue(floorLevel, out List<SlConditionNode>? leaves))
        {
            leaves = SlShopTargetMatcher.ExtractPositiveLeaves(ctx.SlRules, ctx.Mode, floorLevel);
            ctx.ShopLeavesByFloor[floorLevel] = leaves;
        }

        return leaves;
    }

    private static bool TryApplyOptionEffects(
        AbyssEventOptionSnapshot opt,
        double[] baseHps,
        int baseErosion,
        int? baseGold,
        int baseKeys,
        int? maxErosion,
        int requiredAlive,
        int riseDelta,
        int fallDelta,
        int battleGain,
        out double[] nextHps,
        out int nextErosion,
        out int? nextGold,
        out int nextKeys,
        out bool triggeredBattle,
        out double maxPreBattleRisk)
    {
        nextHps = (double[])baseHps.Clone();
        nextErosion = baseErosion;
        nextGold = baseGold;
        nextKeys = baseKeys;
        triggeredBattle = false;
        maxPreBattleRisk = 0.0;

        if (!ApplySingleTarget(opt.TargetType1, opt.Param1, maxErosion, requiredAlive, riseDelta, fallDelta, battleGain,
                nextHps, ref nextErosion, ref nextGold, ref nextKeys, ref triggeredBattle, ref maxPreBattleRisk) ||
            !ApplySingleTarget(opt.TargetType2, opt.Param2, maxErosion, requiredAlive, riseDelta, fallDelta, battleGain,
                nextHps, ref nextErosion, ref nextGold, ref nextKeys, ref triggeredBattle, ref maxPreBattleRisk) ||
            !ApplySingleTarget(opt.TargetType3, opt.Param3, maxErosion, requiredAlive, riseDelta, fallDelta, battleGain,
                nextHps, ref nextErosion, ref nextGold, ref nextKeys, ref triggeredBattle, ref maxPreBattleRisk))
        {
            return false;
        }

        if (SoftBarrierRisk.IsStatePruned(nextHps, nextErosion, requiredAlive, maxErosion))
        {
            return false;
        }

        if (opt.ContentType == ContentTypeNetherGold && opt.Amount > 0 && nextGold.HasValue)
        {
            nextGold = nextGold.Value + opt.Amount;
        }

        return true;
    }

    private static bool ApplySingleTarget(
        int targetType,
        long param,
        int? maxErosion,
        int requiredAlive,
        int riseDelta,
        int fallDelta,
        int battleGain,
        double[] hps,
        ref int erosion,
        ref int? gold,
        ref int keys,
        ref bool triggeredBattle,
        ref double maxPreBattleRisk)
    {
        switch (targetType)
        {
            case TargetTypeHeal:
                SoftBarrierRisk.ApplyUniformHpDeltaPercent(hps, param / 10.0);
                return true;

            case TargetTypeDamage:
                SoftBarrierRisk.ApplyUniformHpDeltaPercent(hps, -(param / 10.0));
                return true;

            case TargetTypeErosion:
                erosion += Math.Max(0, (int)param + riseDelta);
                return true;

            case TargetTypeErosionHeal:
                erosion = Math.Max(0, erosion - Math.Max(0, (int)param + fallDelta));
                return true;

            case TargetTypeNetherGoldUsed:
                if (param > 0 && gold.HasValue)
                {
                    if (gold.Value < param)
                    {
                        return false;
                    }
                    gold = gold.Value - (int)param;
                }
                return true;

            case TargetTypeSubNetherGoldRatio:
                if (param > 0 && gold.HasValue)
                {
                    if (gold.Value < 1)
                    {
                        return false;
                    }

                    int consumed = param >= FullGoldRatioPermille
                        ? gold.Value
                        : (int)((gold.Value * param) / FullGoldRatioPermille);
                    gold = Math.Max(0, gold.Value - consumed);
                }
                return true;

            case TargetTypeTreasureKeyUsed:
            {
                int keyCost = param > 0 ? (int)param : 1;
                if (keys < keyCost)
                {
                    return false;
                }
                keys -= keyCost;
                return true;
            }

            case TargetTypeBattle:
            {
                double preRisk = SoftBarrierRisk.ComputeRisk(hps, erosion, requiredAlive, maxErosion);
                if (double.IsPositiveInfinity(preRisk))
                {
                    return false;
                }
                if (preRisk > maxPreBattleRisk)
                {
                    maxPreBattleRisk = preRisk;
                }
                triggeredBattle = true;
                erosion += battleGain;
                if (gold.HasValue)
                {
                    gold = gold.Value + ConservativeBattleGoldGain;
                }
                return true;
            }

            default:
                return true;
        }
    }

    private static bool TryValidateTelemetry(
        AbyssTelemetrySnapshot? telemetry,
        AbyssMode mode,
        out double[] hps,
        out int erosion,
        out int? maxErosion,
        out int requiredAlive,
        out string? error)
    {
        hps = Array.Empty<double>();
        erosion = 0;
        maxErosion = AbyssNavHelpers.ResolveMaxErosionPoint(mode);
        requiredAlive = 0;
        error = null;

        if (telemetry == null)
        {
            error = "缺少实时遥测数据";
            return false;
        }

        if (telemetry.IsErosionAnomalous || telemetry.ErosionPoint < 0)
        {
            error = "侵蚀度读数异常，已暂停自动规划";
            return false;
        }

        if (!telemetry.ErosionPoint.HasValue)
        {
            error = "无法读取当前侵蚀度";
            return false;
        }

        if (telemetry.PartyMembers == null || telemetry.PartyMembers.Count == 0)
        {
            error = "无法读取队伍成员状态";
            return false;
        }

        hps = new double[telemetry.PartyMembers.Count];
        int alive = 0;
        for (int i = 0; i < telemetry.PartyMembers.Count; i++)
        {
            AbyssPartyMemberSnapshot member = telemetry.PartyMembers[i];
            if (member != null && member.IsAlive && member.HpPercent.HasValue && member.HpPercent.Value > 0.0)
            {
                hps[i] = Math.Clamp(member.HpPercent.Value, 0.0, 100.0);
                alive++;
            }
            else
            {
                hps[i] = 0.0;
            }
        }

        if (alive == 0)
        {
            error = "当前无存活队员";
            return false;
        }

        erosion = telemetry.ErosionPoint.Value;
        requiredAlive = SoftBarrierRisk.ComputeRequiredAliveCount(alive);

        if (SoftBarrierRisk.IsStatePruned(hps, erosion, requiredAlive, maxErosion))
        {
            error = "当前血量或侵蚀度已进入危险/团灭状态";
            return false;
        }

        return true;
    }

    private static AbyssRoutePlan Infeasible(AbyssMode mode, bool available, string reason, int multiplier = 1) => new()
    {
        Available = available,
        Mode = mode,
        IsFeasible = false,
        FailureReason = reason,
        EffectiveMultiplier = multiplier
    };

    private static int CountAlive(double[] hps)
    {
        int count = 0;
        for (int i = 0; i < hps.Length; i++)
        {
            if (hps[i] > 0.0)
            {
                count++;
            }
        }
        return count;
    }

    private static double? MinAliveHp(double[] hps)
    {
        double? min = null;
        for (int i = 0; i < hps.Length; i++)
        {
            if (hps[i] > 0.0 && (!min.HasValue || hps[i] < min.Value))
            {
                min = hps[i];
            }
        }
        return min;
    }

    private static string BuildOptionReason(AbyssEventOptionSnapshot opt, bool triggeredBattle, bool isFullAltarSpend = false)
    {
        if (!string.IsNullOrWhiteSpace(opt.SelectText))
        {
            string reason = triggeredBattle ? $"{opt.SelectText} (含强敌战)" : opt.SelectText;
            return isFullAltarSpend ? $"{reason} (全额献祭)" : reason;
        }

        if (isFullAltarSpend)
        {
            return triggeredBattle ? "祭坛全额献祭 (含强敌战)" : "祭坛全额献祭";
        }

        return triggeredBattle ? "事件选项（含强敌战）" : "事件选项";
    }
}

using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public sealed class AbyssCodePartyCoverage
{
    public double EffectivePassion { get; set; } = 1.0;
    public double EffectiveImpact { get; set; } = 1.0;
    public double EffectiveFront { get; set; } = 1.0;
    public double EffectiveBack { get; set; } = 1.0;
    public int MainMemberCount { get; set; }
    public int PassionCount { get; set; }
    public int ImpactCount { get; set; }
    public int FrontCount { get; set; }
    public int BackCount { get; set; }
    public bool IsSnapshotValid { get; set; }
    public List<string> Diagnostics { get; set; } = new();
}

public sealed class AbyssCodeCandidateBreakdown
{
    public int SlotIndex { get; set; }
    public long CodeId { get; set; }
    public AbyssCodeDomainKind DomainKind { get; set; } = AbyssCodeDomainKind.Unknown;
    public string EffectKey { get; set; } = string.Empty;
    public AbyssCodeSystemKind SystemKind { get; set; } = AbyssCodeSystemKind.None;
    public AbyssCodePositionKind PositionKind { get; set; } = AbyssCodePositionKind.All;
    public AbyssCodeErosionKind ErosionKind { get; set; } = AbyssCodeErosionKind.None;
    public bool IsNegatedHappening { get; set; }
    public bool IsUnknownEffect { get; set; }
    public bool IsFeatureIncomplete { get; set; }
    public bool IsKnownZeroScore { get; set; }
    public bool IsInteractable { get; set; }
    public bool IsMaxLevelBlocked { get; set; }
    public bool IsBlockedByColorGate { get; set; }
    public bool IsBanned { get; set; }
    public bool IsPinned { get; set; }
    public int PinOrderIndex { get; set; } = -1;
    public bool IsBlockedByAllowReplaceOnFull { get; set; }
    public bool IsBlockedByNoReplaceTarget { get; set; }
    public bool IsJointZeroCoverageTriggered { get; set; }
    public double EffectBase { get; set; }
    public double SystemMultiplier { get; set; } = 1.0;
    public double PositionMultiplier { get; set; } = 1.0;
    public double ErosionMultiplier { get; set; } = 1.0;
    public double BaseScore { get; set; }
    public double OwnedScore { get; set; }
    public double LevelMultiplierApplied { get; set; } = 1.0;
    public double NetGain { get; set; }
    public int PowerDelta { get; set; }
    public double TieBreakerMagnitude { get; set; }
    public bool RequiresReplace { get; set; }
    public long? PlannedRemoveCodeId { get; set; }
    public int? PlannedRemoveTabIndex { get; set; }
    public int? PlannedRemoveModelIndex { get; set; }
    public double? PlannedRemoveScore { get; set; }
    public int UsedFallbackTier { get; set; }
    public string StatusLabel { get; set; } = string.Empty;
    public List<string> Diagnostics { get; set; } = new();
}

public sealed class AbyssCodeEvaluationResult
{
    public AbyssCodePickDecision Decision { get; set; } = AbyssCodePickDecision.Wait("未评估");
    public AbyssCodePartyCoverage PartyCoverage { get; set; } = new();
    public List<AbyssCodeCandidateBreakdown> Candidates { get; set; } = new();
    public List<AbyssOwnedCodeSnapshot> EligibleRemoveTargets { get; set; } = new();
    public int FallbackTierUsed { get; set; }
    public bool UsedForcedFallback { get; set; }
    public List<string> Diagnostics { get; set; } = new();
}

public static class AbyssCodeScoringEngine
{
    public const double ScoreTieTolerance = 1e-9;

    public static AbyssCodeEvaluationResult Evaluate(
        AbyssCodeSelectPopupSnapshot snapshot,
        AbyssCodePolicyProfile profile,
        AbyssCodeCatalogIndex catalog,
        AbyssTelemetrySnapshot? telemetry = null)
    {
        if (snapshot == null)
        {
            throw new ArgumentNullException(nameof(snapshot));
        }

        if (profile == null)
        {
            throw new ArgumentNullException(nameof(profile));
        }

        if (catalog == null)
        {
            throw new ArgumentNullException(nameof(catalog));
        }

        var result = new AbyssCodeEvaluationResult();

        if (!snapshot.IsReady || snapshot.IsTouchGuardActive)
        {
            string waitReason = !snapshot.IsReady
                ? "代码选择弹窗尚未就绪，等待稳定"
                : "代码选择弹窗存在触摸保护遮罩（_touchGuardRoot），等待解除";
            result.Decision = AbyssCodePickDecision.Wait(waitReason);
            result.Diagnostics.Add(waitReason);
            result.Decision.Diagnostics.Add(waitReason);
            return result;
        }

        ProfileView policy = ProfileView.From(profile);
        IReadOnlyList<AbyssPartyMemberSnapshot>? partyMembers = snapshot.PartyMembers ?? telemetry?.PartyMembers;
        PartyAnalysis party = AnalyzeParty(partyMembers, policy);
        result.PartyCoverage = party.Coverage;
        result.Diagnostics.AddRange(party.Coverage.Diagnostics);

        AbyssMode mode = snapshot.Mode;
        List<AbyssOwnedCodeSnapshot> ownedCodes = snapshot.OwnedCodes ?? new List<AbyssOwnedCodeSnapshot>();
        int maxCodeCount = snapshot.MaxCodeCount > 0 ? snapshot.MaxCodeCount : catalog.GetMaxCodeCount(mode);

        var evaluated = new List<EvaluatedCandidate>(snapshot.Candidates?.Count ?? 0);
        if (snapshot.Candidates != null)
        {
            for (int i = 0; i < snapshot.Candidates.Count; i++)
            {
                AbyssCodeCandidateSnapshot? candidate = snapshot.Candidates[i];
                if (candidate == null)
                {
                    continue;
                }

                EvaluatedCandidate item = EvaluateCandidate(
                    candidate,
                    mode,
                    snapshot.AllowHappeningAsReplaceSource,
                    ownedCodes,
                    maxCodeCount,
                    policy,
                    catalog,
                    party);

                evaluated.Add(item);
                result.Candidates.Add(item.Breakdown);
            }
        }

        List<ScoredOwnedTarget> defaultRegularTargets = BuildEligibleRemoveTargets(
            ownedCodes,
            mode,
            snapshot.AllowHappeningAsReplaceSource,
            excludeCodeId: null,
            allowRemoveOwnedPin: false,
            policy,
            catalog,
            party,
            result.Diagnostics);
        CopyOwnedTargets(defaultRegularTargets, result.EligibleRemoveTargets);

        var pinPool = new List<AbyssCodeCandidateBreakdown>();
        var normalPool = new List<AbyssCodeCandidateBreakdown>();

        for (int i = 0; i < evaluated.Count; i++)
        {
            EvaluatedCandidate item = evaluated[i];
            AbyssCodeCandidateBreakdown b = item.Breakdown;

            if (!IsHardEligible(b))
            {
                continue;
            }

            bool hasRegularTarget = !b.RequiresReplace || b.PlannedRemoveCodeId.HasValue;
            if (!hasRegularTarget)
            {
                b.StatusLabel = "无替换目标";
                continue;
            }

            if (b.IsBlockedByAllowReplaceOnFull)
            {
                b.StatusLabel = "禁止满槽替换";
                continue;
            }

            if (b.IsBanned)
            {
                b.StatusLabel = "黑名单";
                continue;
            }

            bool passesColorGate = !b.IsBlockedByColorGate;

            if (b.IsPinned && (passesColorGate || policy.PinOverridesColorGate))
            {
                b.StatusLabel = b.RequiresReplace ? "必抓(Pin/替换)" : (item.IsUpgrade ? "必抓(Pin/升级)" : "必抓(Pin)");
                pinPool.Add(b);
            }

            if (!passesColorGate)
            {
                if (!(b.IsPinned && policy.PinOverridesColorGate))
                {
                    b.StatusLabel = b.IsPinned ? "必抓(被颜色门禁拦截)" : "颜色门禁";
                }

                continue;
            }

            if (b.RequiresReplace && b.NetGain <= policy.Advanced.ReplaceMinGainThreshold + ScoreTieTolerance)
            {
                if (!b.IsPinned)
                {
                    b.StatusLabel = "收益不足替换阈值";
                }

                continue;
            }

            if (!b.IsPinned)
            {
                b.StatusLabel = b.IsNegatedHappening
                    ? "负面(Happening)"
                    : (item.IsUpgrade ? "升级候选" : (b.RequiresReplace ? "替换候选" : "正常候选"));
            }

            normalPool.Add(b);
        }

        // Layer 5: Candidate Pin pool
        AbyssCodeCandidateBreakdown? bestPin = SelectBest(pinPool, ComparePinCandidate);
        if (bestPin != null)
        {
            bestPin.UsedFallbackTier = 0;
            result.FallbackTierUsed = 0;
            result.UsedForcedFallback = false;
            result.Decision = BuildPickDecision(bestPin, isUpgrade: FindIsUpgrade(evaluated, bestPin), fallbackTier: 0, "命中白名单 Pin 候选", result.Diagnostics);
            return result;
        }

        AbyssCodeCandidateBreakdown? bestNormal = SelectBest(normalPool, CompareCandidate);
        bool effectiveCanDecline = snapshot.CanDecline && !snapshot.IsForcedGrant;

        // Reroll check (before Decline; honors CanReroll flag directly)
        if (snapshot.CanReroll &&
            (bestNormal == null || bestNormal.NetGain <= policy.Advanced.RerollThreshold + ScoreTieTolerance))
        {
            string reason = bestNormal == null
                ? "无常规可执行候选，触发重随"
                : $"最优候选净收益 {FormatScore(bestNormal.NetGain)} <= 重随阈值 {FormatScore(policy.Advanced.RerollThreshold)}，触发重随";
            result.Decision = AbyssCodePickDecision.Reroll(reason);
            result.Diagnostics.Add(reason);
            result.Decision.Diagnostics.AddRange(result.Diagnostics);
            return result;
        }

        // Decline check
        if (effectiveCanDecline &&
            (bestNormal == null || bestNormal.NetGain <= policy.Advanced.DeclineThreshold + ScoreTieTolerance))
        {
            string reason = bestNormal == null
                ? "无常规可执行候选，触发放弃"
                : $"最优候选净收益 {FormatScore(bestNormal.NetGain)} <= 放弃阈值 {FormatScore(policy.Advanced.DeclineThreshold)}，触发放弃";
            result.Decision = AbyssCodePickDecision.Decline(reason);
            result.Diagnostics.Add(reason);
            result.Decision.Diagnostics.AddRange(result.Diagnostics);
            return result;
        }

        // Normal pick
        if (bestNormal != null)
        {
            bestNormal.UsedFallbackTier = 0;
            result.FallbackTierUsed = 0;
            result.UsedForcedFallback = false;
            result.Decision = BuildPickDecision(bestNormal, isUpgrade: FindIsUpgrade(evaluated, bestNormal), fallbackTier: 0, "命中常规最优候选", result.Diagnostics);
            return result;
        }

        // Layer 6: Forced fallback escalation tiers 1..4 -> 5 (Pause)
        result.UsedForcedFallback = true;

        // Tier 1: relax replaceMinGainThreshold & allowReplaceOnFull
        if (TryPickForcedTier(evaluated, tier: 1, result, out AbyssCodePickDecision? tierDecision))
        {
            result.Decision = tierDecision!;
            return result;
        }

        // Tier 2: relax allowedCategories color gate
        if (TryPickForcedTier(evaluated, tier: 2, result, out tierDecision))
        {
            result.Decision = tierDecision!;
            return result;
        }

        // Tier 3: relax banIds
        if (TryPickForcedTier(evaluated, tier: 3, result, out tierDecision))
        {
            result.Decision = tierDecision!;
            return result;
        }

        // Tier 4: relax owned-Pin protection when regular EligibleRemoveTargets is empty
        if (TryPickForcedTier(evaluated, tier: 4, result, out tierDecision))
        {
            List<ScoredOwnedTarget> tier4Targets = BuildEligibleRemoveTargets(
                ownedCodes,
                mode,
                snapshot.AllowHappeningAsReplaceSource,
                excludeCodeId: null,
                allowRemoveOwnedPin: true,
                policy,
                catalog,
                party,
                diagnostics: null);
            result.EligibleRemoveTargets.Clear();
            CopyOwnedTargets(tier4Targets, result.EligibleRemoveTargets);
            result.Decision = tierDecision!;
            return result;
        }

        // Tier 5: Pause with diagnostics
        result.FallbackTierUsed = 5;
        string pauseReason = "无可识别且可执行的代码候选（全部未知/不可交互/满级或无合法替换目标），已暂停";
        result.Diagnostics.Add(pauseReason);
        AbyssCodePickDecision pauseDecision = AbyssCodePickDecision.Pause(pauseReason);
        pauseDecision.Diagnostics.AddRange(result.Diagnostics);
        result.Decision = pauseDecision;
        return result;
    }

    public static AbyssCodeEvaluationResult EvaluateReplaceOnly(
        AbyssCodeReplaceContext context,
        AbyssCodePolicyProfile profile,
        AbyssCodeCatalogIndex catalog)
    {
        if (context == null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        if (profile == null)
        {
            throw new ArgumentNullException(nameof(profile));
        }

        if (catalog == null)
        {
            throw new ArgumentNullException(nameof(catalog));
        }

        var result = new AbyssCodeEvaluationResult();
        ProfileView policy = ProfileView.From(profile);
        IReadOnlyList<AbyssPartyMemberSnapshot>? partyMembers = context.PartyMembers ?? context.Telemetry?.PartyMembers;
        PartyAnalysis party = AnalyzeParty(partyMembers, policy);
        result.PartyCoverage = party.Coverage;
        result.Diagnostics.AddRange(party.Coverage.Diagnostics);

        List<AbyssOwnedCodeSnapshot> ownedCodes = context.OwnedCodes ?? new List<AbyssOwnedCodeSnapshot>();
        int grantLevel = context.AfterGrantLevel > 0 ? context.AfterGrantLevel : 1;

        double? afterScore = null;
        int? afterPower = null;
        if (catalog.TryGetCode(context.Mode, context.AfterCodeId, out AbyssCodeEntryDto afterEntry))
        {
            AbyssCodeFeature afterFeature = AbyssCodeFeatureExtractor.Extract(afterEntry, grantLevel);
            if (!afterFeature.IsUnknownEffect && !afterFeature.IsFeatureIncomplete)
            {
                ScoreComponents afterComponents = ComputeBaseScore(afterFeature, policy, party, out bool? _);
                if (afterComponents.IsValid)
                {
                    double levelMult = (!afterFeature.IsNegatedHappening && context.Mode == AbyssMode.Nether2)
                        ? policy.Advanced.GetLevelMultiplier(grantLevel)
                        : 1.0;
                    afterScore = NormalizeZero(afterComponents.BaseScore * levelMult);
                    afterPower = AbyssCodeFeatureExtractor.GetPowerAtLevel(afterEntry, grantLevel);
                }
                else
                {
                    result.Diagnostics.Add($"待授予代码 {context.AfterCodeId} 无法计算权重，仅按最小已持有分挑选移除目标");
                }
            }
            else
            {
                result.Diagnostics.Add($"待授予代码 {context.AfterCodeId} 为未知或特征不完整，仅按最小已持有分挑选移除目标");
            }
        }
        else
        {
            result.Diagnostics.Add($"目录中未找到待授予代码 {context.AfterCodeId}，仅按最小已持有分挑选移除目标");
        }

        List<ScoredOwnedTarget> regularTargets = BuildEligibleRemoveTargets(
            ownedCodes,
            context.Mode,
            context.AllowHappeningAsReplaceSource,
            excludeCodeId: context.AfterCodeId,
            allowRemoveOwnedPin: false,
            policy,
            catalog,
            party,
            result.Diagnostics);

        ScoredOwnedTarget? chosen = null;
        if (regularTargets.Count > 0)
        {
            CopyOwnedTargets(regularTargets, result.EligibleRemoveTargets);
            chosen = regularTargets[0];
            result.FallbackTierUsed = 0;
            result.UsedForcedFallback = false;
        }
        else if (!context.CanCancelReplace)
        {
            List<ScoredOwnedTarget> tier4Targets = BuildEligibleRemoveTargets(
                ownedCodes,
                context.Mode,
                context.AllowHappeningAsReplaceSource,
                excludeCodeId: context.AfterCodeId,
                allowRemoveOwnedPin: true,
                policy,
                catalog,
                party,
                diagnostics: null);

            if (tier4Targets.Count > 0)
            {
                CopyOwnedTargets(tier4Targets, result.EligibleRemoveTargets);
                chosen = tier4Targets[0];
                result.FallbackTierUsed = 4;
                result.UsedForcedFallback = true;
                result.Diagnostics.Add("强制替换且常规可替换目标为空，已放宽已持有 Pin 保护");
            }
            else
            {
                result.FallbackTierUsed = 5;
                result.UsedForcedFallback = true;
                string pauseReason = "无合法可替换目标（强制替换），已暂停";
                result.Diagnostics.Add(pauseReason);
                AbyssCodePickDecision pause = AbyssCodePickDecision.Pause(pauseReason);
                pause.Diagnostics.AddRange(result.Diagnostics);
                result.Decision = pause;
                return result;
            }
        }
        else
        {
            result.FallbackTierUsed = 0;
            result.UsedForcedFallback = false;
            string pauseReason = "常规可替换目标为空（可能均受已持有 Pin 保护或不可移除），且允许取消，已暂停";
            result.Diagnostics.Add(pauseReason);
            AbyssCodePickDecision pause = AbyssCodePickDecision.Pause(pauseReason);
            pause.Diagnostics.AddRange(result.Diagnostics);
            result.Decision = pause;
            return result;
        }

        double? netGain = afterScore.HasValue ? NormalizeZero(afterScore.Value - chosen.OwnedScore) : null;
        int? powerDelta = afterPower.HasValue ? afterPower.Value - chosen.Power : null;
        string tierSuffix = result.FallbackTierUsed > 0 ? $" [T{result.FallbackTierUsed}放宽Pin保护]" : string.Empty;
        string reason = netGain.HasValue
            ? $"直接替换: 以 {context.AfterCodeId} 替换 {chosen.Owned.CodeId} (被移除分 {FormatScore(chosen.OwnedScore)}, 净收益 {FormatScore(netGain.Value)}){tierSuffix}"
            : $"直接替换: 以 {context.AfterCodeId} 替换 {chosen.Owned.CodeId} (被移除分 {FormatScore(chosen.OwnedScore)}){tierSuffix}";

        AbyssCodePickDecision decision = AbyssCodePickDecision.ReplaceTarget(
            context.AfterCodeId,
            chosen.Owned.CodeId,
            chosen.Owned.TabIndex,
            chosen.Owned.ModelIndex,
            reason);
        decision.NetGain = netGain;
        decision.PowerDelta = powerDelta;
        decision.Summary = reason;
        decision.Diagnostics.AddRange(result.Diagnostics);
        result.Decision = decision;
        return result;
    }

    private static EvaluatedCandidate EvaluateCandidate(
        AbyssCodeCandidateSnapshot candidate,
        AbyssMode mode,
        bool allowHappeningAsReplaceSource,
        List<AbyssOwnedCodeSnapshot> ownedCodes,
        int maxCodeCount,
        ProfileView policy,
        AbyssCodeCatalogIndex catalog,
        PartyAnalysis party)
    {
        var b = new AbyssCodeCandidateBreakdown
        {
            SlotIndex = candidate.SlotIndex,
            CodeId = candidate.CodeId,
            IsInteractable = candidate.IsInteractable
        };

        if (policy.PinOrder.TryGetValue(candidate.CodeId, out int pinIndex))
        {
            b.IsPinned = true;
            b.PinOrderIndex = pinIndex;
        }

        b.IsBanned = policy.BanSet.Contains(candidate.CodeId);

        if (!catalog.TryGetCode(mode, candidate.CodeId, out AbyssCodeEntryDto entry))
        {
            b.DomainKind = AbyssCodeDomainKind.Unknown;
            b.IsUnknownEffect = true;
            b.IsKnownZeroScore = false;
            b.StatusLabel = "未知代码";
            b.Diagnostics.Add($"目录中未找到代码 {candidate.CodeId} ({mode.ToKey()})");
            return new EvaluatedCandidate(b, null, null, false, 1, 0.0, null, candidate.RuntimePowerDelta);
        }

        bool isMaxLevelBlocked = mode == AbyssMode.Nether2 && candidate.OwnedLevel > 0 && !candidate.CanLevelUp;
        bool isUpgrade = mode == AbyssMode.Nether2 && candidate.OwnedLevel > 0 && candidate.CanLevelUp;
        int grantLevel = candidate.GrantPreviewLevel > 0
            ? candidate.GrantPreviewLevel
            : (isUpgrade ? candidate.OwnedLevel + 1 : 1);

        AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry, grantLevel);
        b.DomainKind = feature.DomainKind;
        b.EffectKey = feature.EffectKey;
        b.SystemKind = feature.SystemKind;
        b.PositionKind = feature.PositionKind;
        b.ErosionKind = feature.ErosionKind;
        b.IsNegatedHappening = feature.IsNegatedHappening;
        b.IsUnknownEffect = feature.IsUnknownEffect;
        b.IsFeatureIncomplete = feature.IsFeatureIncomplete;
        b.TieBreakerMagnitude = feature.IsNegatedHappening ? 0.0 : feature.TieBreakerMagnitude;
        b.IsMaxLevelBlocked = isMaxLevelBlocked;
        b.IsBlockedByColorGate = !policy.AllowedCategories.Contains(entry.Category);
        b.Diagnostics.AddRange(feature.Diagnostics);

        if (candidate.IsHappening && !feature.IsNegatedHappening)
        {
            b.Diagnostics.Add($"运行时标记 IsHappening=true，但目录代码 {candidate.CodeId} DomainKind={feature.DomainKind}");
        }

        if (b.IsUnknownEffect || b.IsFeatureIncomplete || b.DomainKind == AbyssCodeDomainKind.Unknown)
        {
            b.IsKnownZeroScore = false;
            b.StatusLabel = b.IsFeatureIncomplete ? "特征不完整" : "未知代码";
            return new EvaluatedCandidate(b, entry, feature, isUpgrade, grantLevel, 0.0, null, candidate.RuntimePowerDelta);
        }

        ScoreComponents components = ComputeBaseScore(feature, policy, party, out bool? jointTriggered);
        if (!components.IsValid)
        {
            b.IsUnknownEffect = true;
            b.IsKnownZeroScore = false;
            b.StatusLabel = "未知效果键";
            b.Diagnostics.Add(components.Error ?? $"无法识别效果键 {feature.EffectKey}");
            return new EvaluatedCandidate(b, entry, feature, isUpgrade, grantLevel, 0.0, null, candidate.RuntimePowerDelta);
        }

        b.EffectBase = components.EffectBase;
        b.SystemMultiplier = components.SystemMultiplier;
        b.PositionMultiplier = components.PositionMultiplier;
        b.ErosionMultiplier = components.ErosionMultiplier;
        b.BaseScore = components.BaseScore;
        b.IsJointZeroCoverageTriggered = jointTriggered == true;
        b.IsKnownZeroScore = Math.Abs(b.BaseScore) <= ScoreTieTolerance;

        if (b.IsJointZeroCoverageTriggered)
        {
            b.Diagnostics.Add($"联合零覆盖保护触发：主战编队同时满足 {feature.SystemKind} 与 {feature.PositionKind} 的人数为 0，BaseScore 归零");
        }

        if (!b.IsInteractable)
        {
            b.StatusLabel = "不可交互";
        }
        else if (b.IsMaxLevelBlocked)
        {
            b.StatusLabel = "已满级";
        }

        if (isUpgrade)
        {
            double ownedMult = b.IsNegatedHappening ? 1.0 : policy.Advanced.GetLevelMultiplier(candidate.OwnedLevel);
            double grantMult = b.IsNegatedHappening ? 1.0 : policy.Advanced.GetLevelMultiplier(grantLevel);
            b.RequiresReplace = false;
            b.OwnedScore = NormalizeZero(b.BaseScore * ownedMult);
            b.LevelMultiplierApplied = grantMult;

            if (AbyssCodeFeatureExtractor.HasSameNumericLevelEffect(entry, candidate.OwnedLevel, grantLevel))
            {
                b.NetGain = 0.0;
                b.Diagnostics.Add($"代码 {candidate.CodeId} 升级 Lv{candidate.OwnedLevel}->{grantLevel} 数值完全一致（末级哨兵），NetGain=0");
            }
            else if (b.IsNegatedHappening)
            {
                b.NetGain = 0.0;
            }
            else
            {
                b.NetGain = NormalizeZero(b.BaseScore * (grantMult - ownedMult));
            }

            b.PowerDelta = candidate.RuntimePowerDelta ??
                (AbyssCodeFeatureExtractor.GetPowerAtLevel(entry, grantLevel) -
                 AbyssCodeFeatureExtractor.GetPowerAtLevel(entry, candidate.OwnedLevel));

            return new EvaluatedCandidate(b, entry, feature, isUpgrade: true, grantLevel, NormalizeZero(b.BaseScore * grantMult), null, candidate.RuntimePowerDelta);
        }

        // Non-upgrade: New or Replace
        double levelMultiplier = (!b.IsNegatedHappening && mode == AbyssMode.Nether2)
            ? policy.Advanced.GetLevelMultiplier(grantLevel)
            : 1.0;
        double newScore = NormalizeZero(b.BaseScore * levelMultiplier);
        b.LevelMultiplierApplied = levelMultiplier;

        bool needsReplace = candidate.NeedsReplaceBeforeGrant == true ||
                            (candidate.NeedsReplaceBeforeGrant == null && maxCodeCount > 0 && ownedCodes.Count >= maxCodeCount);
        b.RequiresReplace = needsReplace;

        int grantPower = AbyssCodeFeatureExtractor.GetPowerAtLevel(entry, grantLevel);

        if (!needsReplace)
        {
            b.NetGain = newScore;
            b.PowerDelta = candidate.RuntimePowerDelta ?? grantPower;
            return new EvaluatedCandidate(b, entry, feature, isUpgrade: false, grantLevel, newScore, null, candidate.RuntimePowerDelta);
        }

        // Needs replace
        if (!policy.Advanced.AllowReplaceOnFull)
        {
            b.IsBlockedByAllowReplaceOnFull = true;
        }

        long excludeId = candidate.ReplaceRemoveExcludeCodeId is > 0
            ? candidate.ReplaceRemoveExcludeCodeId.Value
            : candidate.CodeId;

        List<ScoredOwnedTarget> regularTargets = BuildEligibleRemoveTargets(
            ownedCodes,
            mode,
            allowHappeningAsReplaceSource,
            excludeId,
            allowRemoveOwnedPin: false,
            policy,
            catalog,
            party,
            diagnostics: null);

        if (regularTargets.Count > 0)
        {
            ScoredOwnedTarget rem = regularTargets[0];
            b.PlannedRemoveCodeId = rem.Owned.CodeId;
            b.PlannedRemoveTabIndex = rem.Owned.TabIndex;
            b.PlannedRemoveModelIndex = rem.Owned.ModelIndex;
            b.PlannedRemoveScore = rem.OwnedScore;
            b.NetGain = NormalizeZero(newScore - rem.OwnedScore);
            b.PowerDelta = candidate.RuntimePowerDelta ?? (grantPower - rem.Power);
            return new EvaluatedCandidate(b, entry, feature, isUpgrade: false, grantLevel, newScore, null, candidate.RuntimePowerDelta);
        }

        b.IsBlockedByNoReplaceTarget = true;
        b.NetGain = newScore;
        b.PowerDelta = candidate.RuntimePowerDelta ?? grantPower;

        List<ScoredOwnedTarget> tier4Targets = BuildEligibleRemoveTargets(
            ownedCodes,
            mode,
            allowHappeningAsReplaceSource,
            excludeId,
            allowRemoveOwnedPin: true,
            policy,
            catalog,
            party,
            diagnostics: null);

        ScoredOwnedTarget? tier4Rem = tier4Targets.Count > 0 ? tier4Targets[0] : null;
        return new EvaluatedCandidate(b, entry, feature, isUpgrade: false, grantLevel, newScore, tier4Rem, candidate.RuntimePowerDelta);
    }

    private static bool TryPickForcedTier(
        List<EvaluatedCandidate> evaluated,
        int tier,
        AbyssCodeEvaluationResult result,
        out AbyssCodePickDecision? decision)
    {
        var pool = new List<AbyssCodeCandidateBreakdown>();
        var byBreakdown = new Dictionary<AbyssCodeCandidateBreakdown, EvaluatedCandidate>();

        for (int i = 0; i < evaluated.Count; i++)
        {
            EvaluatedCandidate item = evaluated[i];
            AbyssCodeCandidateBreakdown b = item.Breakdown;

            if (!IsHardEligible(b))
            {
                continue;
            }

            bool hasTarget = !b.RequiresReplace || b.PlannedRemoveCodeId.HasValue || (tier >= 4 && item.Tier4RemoveTarget != null);
            if (!hasTarget)
            {
                continue;
            }

            // Tier 1 relaxes replaceMinGainThreshold and allowReplaceOnFull
            // Tier 2 additionally relaxes color gate
            if (tier < 2 && b.IsBlockedByColorGate)
            {
                continue;
            }

            // Tier 3 additionally relaxes banIds
            if (tier < 3 && b.IsBanned)
            {
                continue;
            }

            // Tier 4 additionally relaxes owned-Pin protection
            if (tier >= 4 && b.RequiresReplace && !b.PlannedRemoveCodeId.HasValue && item.Tier4RemoveTarget != null)
            {
                pool.Add(BuildTier4Preview(item));
                byBreakdown[pool[pool.Count - 1]] = item;
                continue;
            }

            pool.Add(b);
            byBreakdown[b] = item;
        }

        AbyssCodeCandidateBreakdown? best = SelectBest(pool, CompareCandidate);
        if (best == null)
        {
            decision = null;
            return false;
        }

        EvaluatedCandidate chosenItem = byBreakdown[best];
        if (tier >= 4 && !ReferenceEquals(best, chosenItem.Breakdown))
        {
            // Commit chosen Tier 4 replacement details onto the breakdown
            AbyssCodeCandidateBreakdown target = chosenItem.Breakdown;
            target.PlannedRemoveCodeId = best.PlannedRemoveCodeId;
            target.PlannedRemoveTabIndex = best.PlannedRemoveTabIndex;
            target.PlannedRemoveModelIndex = best.PlannedRemoveModelIndex;
            target.PlannedRemoveScore = best.PlannedRemoveScore;
            target.NetGain = best.NetGain;
            target.PowerDelta = best.PowerDelta;
            target.Diagnostics.Add("强制降级 T4：常规可替换目标为空，已放宽已持有 Pin 保护");
            best = target;
        }

        best.UsedFallbackTier = tier;
        best.StatusLabel = $"降级兜底(T{tier})";
        result.FallbackTierUsed = tier;

        string tierReason = tier switch
        {
            1 => "强制降级 T1（放宽替换阈值与 allowReplaceOnFull）",
            2 => "强制降级 T2（放宽颜色门禁）",
            3 => "强制降级 T3（放宽黑名单）",
            4 => "强制降级 T4（放宽已持有 Pin 保护）",
            _ => $"强制降级 T{tier}"
        };

        decision = BuildPickDecision(best, chosenItem.IsUpgrade, tier, tierReason, result.Diagnostics);
        return true;
    }

    private static AbyssCodeCandidateBreakdown BuildTier4Preview(EvaluatedCandidate item)
    {
        AbyssCodeCandidateBreakdown src = item.Breakdown;
        ScoredOwnedTarget rem = item.Tier4RemoveTarget!;
        int grantPower = item.Entry != null ? AbyssCodeFeatureExtractor.GetPowerAtLevel(item.Entry, item.GrantLevel) : src.PowerDelta;

        return new AbyssCodeCandidateBreakdown
        {
            SlotIndex = src.SlotIndex,
            CodeId = src.CodeId,
            DomainKind = src.DomainKind,
            EffectKey = src.EffectKey,
            SystemKind = src.SystemKind,
            PositionKind = src.PositionKind,
            ErosionKind = src.ErosionKind,
            IsNegatedHappening = src.IsNegatedHappening,
            TieBreakerMagnitude = src.TieBreakerMagnitude,
            RequiresReplace = true,
            PlannedRemoveCodeId = rem.Owned.CodeId,
            PlannedRemoveTabIndex = rem.Owned.TabIndex,
            PlannedRemoveModelIndex = rem.Owned.ModelIndex,
            PlannedRemoveScore = rem.OwnedScore,
            NetGain = NormalizeZero(item.NewScore - rem.OwnedScore),
            PowerDelta = item.RuntimePowerDelta ?? (grantPower - rem.Power)
        };
    }

    private static AbyssCodePickDecision BuildPickDecision(
        AbyssCodeCandidateBreakdown b,
        bool isUpgrade,
        int fallbackTier,
        string prefix,
        List<string> diagnostics)
    {
        AbyssCodePickDecision decision;
        string summary;

        if (isUpgrade)
        {
            summary = $"{prefix}: 升级槽位#{b.SlotIndex} 代码 {b.CodeId} (净收益 {FormatScore(b.NetGain)}, 战力差 {b.PowerDelta})";
            decision = AbyssCodePickDecision.Upgrade(b.SlotIndex, b.CodeId, summary, b.NetGain, b.PowerDelta);
        }
        else if (b.RequiresReplace)
        {
            long removeId = b.PlannedRemoveCodeId ?? 0;
            summary = $"{prefix}: 选择槽位#{b.SlotIndex} 代码 {b.CodeId} 替换 {removeId} (净收益 {FormatScore(b.NetGain)}, 战力差 {b.PowerDelta})";
            decision = AbyssCodePickDecision.Replace(
                b.SlotIndex,
                b.CodeId,
                removeId,
                b.PlannedRemoveTabIndex,
                b.PlannedRemoveModelIndex,
                summary,
                b.NetGain,
                b.PowerDelta);
        }
        else
        {
            summary = $"{prefix}: 选择槽位#{b.SlotIndex} 代码 {b.CodeId} (净收益 {FormatScore(b.NetGain)}, 战力差 {b.PowerDelta})";
            decision = AbyssCodePickDecision.Select(b.SlotIndex, summary);
            decision.SelectedCodeId = b.CodeId;
            decision.RequiresReplace = false;
            decision.NetGain = b.NetGain;
            decision.PowerDelta = b.PowerDelta;
        }

        if (fallbackTier > 0)
        {
            diagnostics.Add(summary);
        }

        decision.Summary = summary;
        decision.Diagnostics.AddRange(diagnostics);
        decision.Diagnostics.AddRange(b.Diagnostics);
        return decision;
    }

    private static List<ScoredOwnedTarget> BuildEligibleRemoveTargets(
        List<AbyssOwnedCodeSnapshot> ownedCodes,
        AbyssMode mode,
        bool allowHappeningAsReplaceSource,
        long? excludeCodeId,
        bool allowRemoveOwnedPin,
        ProfileView policy,
        AbyssCodeCatalogIndex catalog,
        PartyAnalysis party,
        List<string>? diagnostics)
    {
        var result = new List<ScoredOwnedTarget>();

        for (int i = 0; i < ownedCodes.Count; i++)
        {
            AbyssOwnedCodeSnapshot? owned = ownedCodes[i];
            if (owned == null)
            {
                continue;
            }

            if (!owned.CanRemoveOnReplace || !owned.IsInteractable)
            {
                continue;
            }

            if (excludeCodeId.HasValue && owned.CodeId == excludeCodeId.Value)
            {
                continue;
            }

            bool isOwnedPin = policy.PinOrder.ContainsKey(owned.CodeId);
            if (isOwnedPin && !allowRemoveOwnedPin)
            {
                continue;
            }

            int ownedLevel = owned.Level > 0 ? owned.Level : 1;
            if (!catalog.TryGetCode(mode, owned.CodeId, out AbyssCodeEntryDto entry))
            {
                diagnostics?.Add($"已持有代码 {owned.CodeId} 未在目录中找到，已从替换目标池排除");
                continue;
            }

            AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry, ownedLevel);
            bool isHappening = owned.IsHappening || feature.IsNegatedHappening;
            if (isHappening && !allowHappeningAsReplaceSource)
            {
                continue;
            }

            if (feature.IsUnknownEffect || feature.IsFeatureIncomplete || feature.DomainKind == AbyssCodeDomainKind.Unknown)
            {
                diagnostics?.Add($"已持有代码 {owned.CodeId} 特征未知或不完整，已从替换目标池排除");
                continue;
            }

            ScoreComponents components = ComputeBaseScore(feature, policy, party, out bool? _);
            if (!components.IsValid)
            {
                diagnostics?.Add($"已持有代码 {owned.CodeId} 无法计算权重，已从替换目标池排除");
                continue;
            }

            double levelMult = (!feature.IsNegatedHappening && mode == AbyssMode.Nether2)
                ? policy.Advanced.GetLevelMultiplier(ownedLevel)
                : 1.0;
            double ownedScore = NormalizeZero(components.BaseScore * levelMult);
            int power = owned.Power ?? AbyssCodeFeatureExtractor.GetPowerAtLevel(entry, ownedLevel);

            result.Add(new ScoredOwnedTarget(owned, ownedScore, power));
        }

        result.Sort(CompareOwnedTarget);
        return result;
    }

    private static int CompareOwnedTarget(ScoredOwnedTarget a, ScoredOwnedTarget b)
    {
        if (Math.Abs(a.OwnedScore - b.OwnedScore) > ScoreTieTolerance)
        {
            return a.OwnedScore.CompareTo(b.OwnedScore); // lower owned score removed first
        }

        if (a.Power != b.Power)
        {
            return a.Power.CompareTo(b.Power); // lower power removed first
        }

        return a.Owned.CodeId.CompareTo(b.Owned.CodeId); // lower CodeId deterministic
    }

    private static void CopyOwnedTargets(List<ScoredOwnedTarget> src, List<AbyssOwnedCodeSnapshot> dest)
    {
        for (int i = 0; i < src.Count; i++)
        {
            dest.Add(src[i].Owned);
        }
    }

    private static bool IsHardEligible(AbyssCodeCandidateBreakdown b)
    {
        return b.IsInteractable &&
               !b.IsUnknownEffect &&
               !b.IsFeatureIncomplete &&
               b.DomainKind != AbyssCodeDomainKind.Unknown &&
               !b.IsMaxLevelBlocked;
    }

    private static ScoreComponents ComputeBaseScore(
        AbyssCodeFeature feature,
        ProfileView policy,
        PartyAnalysis party,
        out bool? jointZeroCoverageTriggered)
    {
        jointZeroCoverageTriggered = false;

        switch (feature.DomainKind)
        {
            case AbyssCodeDomainKind.Happening:
            {
                double? posWeight = policy.Effects.GetWeight(feature.EffectKey);
                if (!posWeight.HasValue)
                {
                    return ScoreComponents.Invalid($"未映射的负面效果键: {feature.EffectKey}");
                }

                double baseScore = NormalizeZero(-posWeight.Value);
                return new ScoreComponents(true, baseScore, 1.0, 1.0, 1.0, baseScore, null);
            }

            case AbyssCodeDomainKind.MetaReward:
            {
                double baseScore = NormalizeZero(policy.Meta.ResearchPoint);
                return new ScoreComponents(true, baseScore, 1.0, 1.0, 1.0, baseScore, null);
            }

            case AbyssCodeDomainKind.ErosionModifier:
            {
                return new ScoreComponents(true, 0.0, 1.0, 1.0, 1.0, 0.0, null);
            }

            case AbyssCodeDomainKind.Combat:
            {
                double? effectWeight = policy.Effects.GetWeight(feature.EffectKey);
                if (!effectWeight.HasValue)
                {
                    return ScoreComponents.Invalid($"未映射的战斗效果键: {feature.EffectKey}");
                }

                double sysMult = feature.SystemKind switch
                {
                    AbyssCodeSystemKind.Passion => party.Coverage.EffectivePassion,
                    AbyssCodeSystemKind.Impact => party.Coverage.EffectiveImpact,
                    _ => 1.0
                };

                double posMult = feature.PositionKind switch
                {
                    AbyssCodePositionKind.Front => party.Coverage.EffectiveFront,
                    AbyssCodePositionKind.Back => party.Coverage.EffectiveBack,
                    _ => 1.0
                };

                double eroMult = feature.ErosionKind switch
                {
                    AbyssCodeErosionKind.Linear => policy.Erosion.Linear,
                    AbyssCodeErosionKind.Threshold => policy.Erosion.Threshold,
                    _ => 1.0
                };

                double baseScore = NormalizeZero(effectWeight.Value * sysMult * posMult * eroMult);

                if (party.Coverage.IsSnapshotValid &&
                    feature.HasHardElementRestriction &&
                    (feature.SystemKind == AbyssCodeSystemKind.Passion || feature.SystemKind == AbyssCodeSystemKind.Impact) &&
                    (feature.PositionKind == AbyssCodePositionKind.Front || feature.PositionKind == AbyssCodePositionKind.Back) &&
                    IsAdaptive(GetSystemSetting(policy, feature.SystemKind)) &&
                    IsAdaptive(GetPositionSetting(policy, feature.PositionKind)) &&
                    party.GetJointCount(feature.SystemKind, feature.PositionKind) == 0)
                {
                    jointZeroCoverageTriggered = true;
                    baseScore = 0.0;
                }

                return new ScoreComponents(true, effectWeight.Value, sysMult, posMult, eroMult, baseScore, null);
            }

            default:
                return ScoreComponents.Invalid($"未知 DomainKind: {feature.DomainKind}");
        }
    }

    private static PartyAnalysis AnalyzeParty(IReadOnlyList<AbyssPartyMemberSnapshot>? partyMembers, ProfileView policy)
    {
        var coverage = new AbyssCodePartyCoverage();
        int pf = 0, pb = 0, imf = 0, imb = 0;

        if (partyMembers == null)
        {
            coverage.IsSnapshotValid = false;
            coverage.Diagnostics.Add("编队快照缺失，自适应权重回退为 1.0");
        }
        else
        {
            for (int i = 0; i < partyMembers.Count; i++)
            {
                AbyssPartyMemberSnapshot? m = partyMembers[i];
                if (m == null || m.CharacterId <= 0 || (m.PartyPosition != 1 && m.PartyPosition != 2))
                {
                    continue;
                }

                // Static snapshot: intentionally ignore IsAlive / HpPercent / Power
                coverage.MainMemberCount++;

                bool isFront = m.PartyPosition == 1;
                if (isFront)
                {
                    coverage.FrontCount++;
                }
                else
                {
                    coverage.BackCount++;
                }

                AbyssCodeSystemKind sys = ResolveMemberSystem(m, coverage.Diagnostics);
                if (sys == AbyssCodeSystemKind.Passion)
                {
                    coverage.PassionCount++;
                    if (isFront) pf++; else pb++;
                }
                else if (sys == AbyssCodeSystemKind.Impact)
                {
                    coverage.ImpactCount++;
                    if (isFront) imf++; else imb++;
                }
            }

            if (coverage.MainMemberCount > 0)
            {
                coverage.IsSnapshotValid = true;
            }
            else
            {
                coverage.IsSnapshotValid = false;
                coverage.Diagnostics.Add("主战编队人数为 0，自适应权重回退为 1.0");
            }
        }

        coverage.EffectivePassion = ResolveAdaptiveMultiplier(policy.System.Passion, coverage.PassionCount, coverage);
        coverage.EffectiveImpact = ResolveAdaptiveMultiplier(policy.System.Impact, coverage.ImpactCount, coverage);
        coverage.EffectiveFront = ResolveAdaptiveMultiplier(policy.Position.Front, coverage.FrontCount, coverage);
        coverage.EffectiveBack = ResolveAdaptiveMultiplier(policy.Position.Back, coverage.BackCount, coverage);

        return new PartyAnalysis(coverage, pf, pb, imf, imb);
    }

    private static AbyssCodeSystemKind ResolveMemberSystem(AbyssPartyMemberSnapshot m, List<string> diagnostics)
    {
        switch (m.ElementType)
        {
            case 2: // Fire
            case 3: // Water
            case 4: // Earth
                return AbyssCodeSystemKind.Passion;

            case 1: // Artifact
            case 5: // Light
            case 6: // Dark
                return AbyssCodeSystemKind.Impact;

            case 0:  // None
            case 99: // All
                if (m.ManaType == 2)
                {
                    diagnostics.Add($"成员 CharacterId={m.CharacterId} ElementType={m.ElementType}，回退 ManaType=Passion");
                    return AbyssCodeSystemKind.Passion;
                }

                if (m.ManaType == 3)
                {
                    diagnostics.Add($"成员 CharacterId={m.CharacterId} ElementType={m.ElementType}，回退 ManaType=Impact");
                    return AbyssCodeSystemKind.Impact;
                }

                diagnostics.Add($"成员 CharacterId={m.CharacterId} ElementType={m.ElementType} 且 ManaType={m.ManaType} 无法归类，仅计入主战总人数");
                return AbyssCodeSystemKind.None;

            default:
                diagnostics.Add($"成员 CharacterId={m.CharacterId} ElementType={m.ElementType} 无法归类，仅计入主战总人数");
                return AbyssCodeSystemKind.None;
        }
    }

    private static double ResolveAdaptiveMultiplier(
        AbyssCodeAdaptiveWeightSetting setting,
        int count,
        AbyssCodePartyCoverage coverage)
    {
        if (!IsAdaptive(setting))
        {
            return setting.Value;
        }

        if (!coverage.IsSnapshotValid || coverage.MainMemberCount <= 0)
        {
            return 1.0;
        }

        return count / (double)coverage.MainMemberCount;
    }

    private static AbyssCodeAdaptiveWeightSetting GetSystemSetting(ProfileView policy, AbyssCodeSystemKind systemKind) =>
        systemKind == AbyssCodeSystemKind.Passion ? policy.System.Passion : policy.System.Impact;

    private static AbyssCodeAdaptiveWeightSetting GetPositionSetting(ProfileView policy, AbyssCodePositionKind positionKind) =>
        positionKind == AbyssCodePositionKind.Front ? policy.Position.Front : policy.Position.Back;

    private static bool IsAdaptive(AbyssCodeAdaptiveWeightSetting setting) =>
        string.Equals(setting.Mode, AbyssCodeWeightModes.Adaptive, StringComparison.OrdinalIgnoreCase);

    private static int ComparePinCandidate(AbyssCodeCandidateBreakdown a, AbyssCodeCandidateBreakdown b)
    {
        if (a.PinOrderIndex != b.PinOrderIndex)
        {
            return a.PinOrderIndex.CompareTo(b.PinOrderIndex); // lower pinIds index wins
        }

        return CompareCandidate(a, b);
    }

    private static int CompareCandidate(AbyssCodeCandidateBreakdown a, AbyssCodeCandidateBreakdown b)
    {
        if (Math.Abs(a.NetGain - b.NetGain) > ScoreTieTolerance)
        {
            return b.NetGain.CompareTo(a.NetGain); // higher NetGain wins
        }

        // TieBreakerMagnitude ONLY when neither is Happening and both share the same non-empty EffectKey
        if (!a.IsNegatedHappening &&
            !b.IsNegatedHappening &&
            a.EffectKey.Length > 0 &&
            string.Equals(a.EffectKey, b.EffectKey, StringComparison.Ordinal) &&
            Math.Abs(a.TieBreakerMagnitude - b.TieBreakerMagnitude) > ScoreTieTolerance)
        {
            return b.TieBreakerMagnitude.CompareTo(a.TieBreakerMagnitude); // higher magnitude wins
        }

        if (a.PowerDelta != b.PowerDelta)
        {
            return b.PowerDelta.CompareTo(a.PowerDelta); // higher level-aware PowerDelta wins
        }

        return a.SlotIndex.CompareTo(b.SlotIndex); // lower SlotIndex deterministic
    }

    private static AbyssCodeCandidateBreakdown? SelectBest(
        List<AbyssCodeCandidateBreakdown> pool,
        Comparison<AbyssCodeCandidateBreakdown> comparison)
    {
        if (pool.Count == 0)
        {
            return null;
        }

        AbyssCodeCandidateBreakdown best = pool[0];
        for (int i = 1; i < pool.Count; i++)
        {
            if (comparison(pool[i], best) < 0)
            {
                best = pool[i];
            }
        }

        return best;
    }

    private static bool FindIsUpgrade(List<EvaluatedCandidate> evaluated, AbyssCodeCandidateBreakdown breakdown)
    {
        for (int i = 0; i < evaluated.Count; i++)
        {
            if (ReferenceEquals(evaluated[i].Breakdown, breakdown))
            {
                return evaluated[i].IsUpgrade;
            }
        }

        return false;
    }

    private static double NormalizeZero(double value) => value == 0.0 ? 0.0 : value;

    private static string FormatScore(double value) => NormalizeZero(value).ToString("0.###");

    private sealed class ProfileView
    {
        public HashSet<int> AllowedCategories { get; }
        public bool PinOverridesColorGate { get; }
        public Dictionary<long, int> PinOrder { get; }
        public HashSet<long> BanSet { get; }
        public AbyssCodeSystemWeights System { get; }
        public AbyssCodePositionWeights Position { get; }
        public AbyssCodeErosionWeights Erosion { get; }
        public AbyssCodeEffectWeights Effects { get; }
        public AbyssCodeMetaWeights Meta { get; }
        public AbyssCodeAdvancedSettings Advanced { get; }

        private ProfileView(
            HashSet<int> allowedCategories,
            bool pinOverridesColorGate,
            Dictionary<long, int> pinOrder,
            HashSet<long> banSet,
            AbyssCodeSystemWeights system,
            AbyssCodePositionWeights position,
            AbyssCodeErosionWeights erosion,
            AbyssCodeEffectWeights effects,
            AbyssCodeMetaWeights meta,
            AbyssCodeAdvancedSettings advanced)
        {
            AllowedCategories = allowedCategories;
            PinOverridesColorGate = pinOverridesColorGate;
            PinOrder = pinOrder;
            BanSet = banSet;
            System = system;
            Position = position;
            Erosion = erosion;
            Effects = effects;
            Meta = meta;
            Advanced = advanced;
        }

        public static ProfileView From(AbyssCodePolicyProfile profile)
        {
            var allowed = new HashSet<int>();
            if (profile.AllowedCategories != null)
            {
                for (int i = 0; i < profile.AllowedCategories.Count; i++)
                {
                    allowed.Add(profile.AllowedCategories[i]);
                }
            }

            var pinOrder = new Dictionary<long, int>();
            if (profile.PinIds != null)
            {
                for (int i = 0; i < profile.PinIds.Count; i++)
                {
                    long id = profile.PinIds[i];
                    if (!pinOrder.ContainsKey(id))
                    {
                        pinOrder[id] = i;
                    }
                }
            }

            var banSet = new HashSet<long>();
            if (profile.BanIds != null)
            {
                for (int i = 0; i < profile.BanIds.Count; i++)
                {
                    banSet.Add(profile.BanIds[i]);
                }
            }

            AbyssCodeSystemWeights system = profile.System ?? new AbyssCodeSystemWeights();
            system.Passion ??= new AbyssCodeAdaptiveWeightSetting();
            system.Impact ??= new AbyssCodeAdaptiveWeightSetting();

            AbyssCodePositionWeights position = profile.Position ?? new AbyssCodePositionWeights();
            position.Front ??= new AbyssCodeAdaptiveWeightSetting();
            position.Back ??= new AbyssCodeAdaptiveWeightSetting();

            return new ProfileView(
                allowed,
                profile.PinOverridesColorGate,
                pinOrder,
                banSet,
                system,
                position,
                profile.Erosion ?? new AbyssCodeErosionWeights(),
                profile.Effects ?? new AbyssCodeEffectWeights(),
                profile.Meta ?? new AbyssCodeMetaWeights(),
                profile.Advanced ?? new AbyssCodeAdvancedSettings());
        }
    }

    private readonly struct PartyAnalysis
    {
        public readonly AbyssCodePartyCoverage Coverage;
        private readonly int _passionFront;
        private readonly int _passionBack;
        private readonly int _impactFront;
        private readonly int _impactBack;

        public PartyAnalysis(
            AbyssCodePartyCoverage coverage,
            int passionFront,
            int passionBack,
            int impactFront,
            int impactBack)
        {
            Coverage = coverage;
            _passionFront = passionFront;
            _passionBack = passionBack;
            _impactFront = impactFront;
            _impactBack = impactBack;
        }

        public int GetJointCount(AbyssCodeSystemKind system, AbyssCodePositionKind position)
        {
            return (system, position) switch
            {
                (AbyssCodeSystemKind.Passion, AbyssCodePositionKind.Front) => _passionFront,
                (AbyssCodeSystemKind.Passion, AbyssCodePositionKind.Back) => _passionBack,
                (AbyssCodeSystemKind.Impact, AbyssCodePositionKind.Front) => _impactFront,
                (AbyssCodeSystemKind.Impact, AbyssCodePositionKind.Back) => _impactBack,
                _ => 0
            };
        }
    }

    private readonly struct ScoreComponents
    {
        public readonly bool IsValid;
        public readonly double EffectBase;
        public readonly double SystemMultiplier;
        public readonly double PositionMultiplier;
        public readonly double ErosionMultiplier;
        public readonly double BaseScore;
        public readonly string? Error;

        public ScoreComponents(
            bool isValid,
            double effectBase,
            double systemMultiplier,
            double positionMultiplier,
            double erosionMultiplier,
            double baseScore,
            string? error)
        {
            IsValid = isValid;
            EffectBase = effectBase;
            SystemMultiplier = systemMultiplier;
            PositionMultiplier = positionMultiplier;
            ErosionMultiplier = erosionMultiplier;
            BaseScore = baseScore;
            Error = error;
        }

        public static ScoreComponents Invalid(string error) => new(false, 0.0, 1.0, 1.0, 1.0, 0.0, error);
    }

    private sealed class ScoredOwnedTarget
    {
        public AbyssOwnedCodeSnapshot Owned { get; }
        public double OwnedScore { get; }
        public int Power { get; }

        public ScoredOwnedTarget(AbyssOwnedCodeSnapshot owned, double ownedScore, int power)
        {
            Owned = owned;
            OwnedScore = ownedScore;
            Power = power;
        }
    }

    private sealed class EvaluatedCandidate
    {
        public AbyssCodeCandidateBreakdown Breakdown { get; }
        public AbyssCodeEntryDto? Entry { get; }
        public AbyssCodeFeature? Feature { get; }
        public bool IsUpgrade { get; }
        public int GrantLevel { get; }
        public double NewScore { get; }
        public ScoredOwnedTarget? Tier4RemoveTarget { get; }
        public int? RuntimePowerDelta { get; }

        public EvaluatedCandidate(
            AbyssCodeCandidateBreakdown breakdown,
            AbyssCodeEntryDto? entry,
            AbyssCodeFeature? feature,
            bool isUpgrade,
            int grantLevel,
            double newScore,
            ScoredOwnedTarget? tier4RemoveTarget,
            int? runtimePowerDelta)
        {
            Breakdown = breakdown;
            Entry = entry;
            Feature = feature;
            IsUpgrade = isUpgrade;
            GrantLevel = grantLevel;
            NewScore = newScore;
            Tier4RemoveTarget = tier4RemoveTarget;
            RuntimePowerDelta = runtimePowerDelta;
        }
    }
}

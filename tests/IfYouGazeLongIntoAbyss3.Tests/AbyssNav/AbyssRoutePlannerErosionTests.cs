using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public sealed class AbyssRoutePlannerErosionTests
{
    private static AbyssTelemetrySnapshot MakeTelemetry(
        double hp = 100.0,
        int erosion = 0,
        int? maxErosion = 100,
        int usedTicket = 1,
        int? gold = 0,
        int? keys = 0,
        bool has30024 = false,
        bool has40024 = false,
        bool? hasBlue5 = null,
        int? riseDelta = null,
        int? fallDelta = null,
        bool hasResolvedModifiers = false)
    {
        return new AbyssTelemetrySnapshot
        {
            FloorLevel = 91,
            ErosionPoint = erosion,
            MaxErosionPoint = maxErosion,
            UsedTicket = usedTicket,
            EffectiveMultiplier = Math.Max(1, usedTicket),
            NetherGold = gold,
            TreasureKey = keys,
            HasErosionReduceCode30024 = has30024,
            HasErosionEnhanceCode40024 = has40024,
            HasBlue5ErosionSkill = hasBlue5,
            ErosionRiseDelta = riseDelta,
            ErosionFallDelta = fallDelta,
            HasResolvedErosionModifiers = hasResolvedModifiers,
            AliveCount = hp > 0 ? 4 : 0,
            PartyMembers = new List<AbyssPartyMemberSnapshot>
            {
                new() { PartyIndex = 0, CharacterId = 1, PartyPosition = 1, IsAlive = hp > 0, HpPercent = hp, ElementType = 1, ManaType = 1 },
                new() { PartyIndex = 1, CharacterId = 2, PartyPosition = 2, IsAlive = hp > 0, HpPercent = hp, ElementType = 1, ManaType = 1 },
                new() { PartyIndex = 2, CharacterId = 3, PartyPosition = 3, IsAlive = hp > 0, HpPercent = hp, ElementType = 1, ManaType = 1 },
                new() { PartyIndex = 3, CharacterId = 4, PartyPosition = 4, IsAlive = hp > 0, HpPercent = hp, ElementType = 1, ManaType = 1 }
            }
        };
    }

    private static AbyssMapNodeSnapshot MakeNode(
        int floor,
        long id,
        AbyssNodeType type,
        int pos = 0,
        bool isCurrent = false,
        bool isUnlocked = false,
        params string[] nextKeys)
    {
        return new AbyssMapNodeSnapshot
        {
            NodeKey = AbyssNavHelpers.MakeNodeKey(floor, id),
            MapFloorId = id,
            FloorLevel = floor,
            FloorIndex = floor,
            FloorPosition = pos,
            RawFloorType = (int)type,
            NodeType = type,
            IsCurrent = isCurrent,
            IsUnlocked = isUnlocked,
            NextKeys = nextKeys.ToList()
        };
    }

    [Fact]
    public void ResolveErosionDeltas_NullTelemetry_ReturnsZero()
    {
        Assert.Equal((0, 0), AbyssNavHelpers.ResolveErosionDeltas(null));
    }

    [Fact]
    public void ResolveErosionDeltas_ResolvedZero_IsTrustedWithoutDoubleAddingBlue5()
    {
        var telemetry = MakeTelemetry(
            has30024: true,
            has40024: false,
            hasBlue5: true,
            riseDelta: 0,
            fallDelta: 0,
            hasResolvedModifiers: true);

        Assert.Equal((0, 0), AbyssNavHelpers.ResolveErosionDeltas(telemetry));
    }

    [Fact]
    public void ResolveErosionDeltas_ResolvedValues_Support30024PlusBlue5AndProgressiveParams()
    {
        var code30024PlusBlue5 = MakeTelemetry(
            has30024: true,
            hasBlue5: true,
            riseDelta: -10,
            fallDelta: 10,
            hasResolvedModifiers: true);
        Assert.Equal((-10, 10), AbyssNavHelpers.ResolveErosionDeltas(code30024PlusBlue5));

        var n2Lv1 = MakeTelemetry(riseDelta: -1, fallDelta: 1, hasResolvedModifiers: true);
        Assert.Equal((-1, 1), AbyssNavHelpers.ResolveErosionDeltas(n2Lv1));

        var n2Lv2 = MakeTelemetry(riseDelta: -3, fallDelta: 3, hasResolvedModifiers: true);
        Assert.Equal((-3, 3), AbyssNavHelpers.ResolveErosionDeltas(n2Lv2));
    }

    [Fact]
    public void ResolveErosionDeltas_UnresolvedOrIncomplete_FallsBackToLegacyComputeErosionDeltas()
    {
        var flagFalse = MakeTelemetry(
            has30024: true,
            hasBlue5: true,
            riseDelta: -10,
            fallDelta: 10,
            hasResolvedModifiers: false);
        Assert.Equal((-5, 5), AbyssNavHelpers.ResolveErosionDeltas(flagFalse));

        var missingFall = MakeTelemetry(
            has30024: false,
            has40024: true,
            riseDelta: -10,
            fallDelta: null,
            hasResolvedModifiers: true);
        Assert.Equal((5, -5), AbyssNavHelpers.ResolveErosionDeltas(missingFall));

        var missingRise = MakeTelemetry(
            has30024: true,
            has40024: true,
            riseDelta: null,
            fallDelta: 10,
            hasResolvedModifiers: true);
        Assert.Equal((0, 0), AbyssNavHelpers.ResolveErosionDeltas(missingRise));

        var neither = MakeTelemetry(has30024: false, has40024: false, hasResolvedModifiers: false);
        Assert.Equal((0, 0), AbyssNavHelpers.ResolveErosionDeltas(neither));
    }

    [Fact]
    public void Plan_UsesResolvedErosionDeltas_ForBattleCleanseAndEventNodes()
    {
        static AbyssMapSnapshot MakeLinearPlan(AbyssTelemetrySnapshot telemetry)
        {
            AbyssMapNodeSnapshot evtNode = MakeNode(94, 4, AbyssNodeType.Event);
            evtNode.EventOptions.Add(new AbyssEventOptionSnapshot
            {
                PartId = 901,
                SlotIndex = 0,
                TargetType1 = AbyssRoutePlanner.TargetTypeErosion,
                Param1 = 10,
                IsSelectable = true
            });

            return new AbyssMapSnapshot
            {
                Available = true,
                Mode = AbyssMode.Nether1,
                CurrentNodeKey = "91:1",
                Telemetry = telemetry,
                Nodes =
                {
                    MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                    MakeNode(92, 2, AbyssNodeType.Recovery, isUnlocked: true, nextKeys: "93:3"),
                    MakeNode(93, 3, AbyssNodeType.Battle, nextKeys: "94:4"),
                    evtNode
                }
            };
        }

        // 30024 + Blue5: (-10, 10) -> cleanse 30+10=40 (50 -> 10), battle max(0, 5-10)=0, event max(0, 10-10)=0 -> end 10.
        AbyssRoutePlan planBlue5 = AbyssRoutePlanner.Plan(MakeLinearPlan(
            MakeTelemetry(erosion: 50, has30024: true, hasBlue5: true, riseDelta: -10, fallDelta: 10, hasResolvedModifiers: true)));
        Assert.True(planBlue5.IsFeasible);
        Assert.Equal("cleanse", planBlue5.NodeChoices.Single(c => c.NodeKey == "92:2").ChosenKind);
        Assert.Equal(10, planBlue5.EndErosion);

        // Explicit resolved (0, 0) must NOT fall back to 30024 or double-add Blue5:
        // cleanse 30 (50 -> 20), battle +5 -> 25, event +10 -> end 35.
        AbyssRoutePlan planZero = AbyssRoutePlanner.Plan(MakeLinearPlan(
            MakeTelemetry(erosion: 50, has30024: true, hasBlue5: true, riseDelta: 0, fallDelta: 0, hasResolvedModifiers: true)));
        Assert.True(planZero.IsFeasible);
        Assert.Equal(35, planZero.EndErosion);

        // Unresolved falls back to legacy ComputeErosionDeltas(true, false) = (-5, 5):
        // cleanse 35 (50 -> 15), battle max(0, 5-5)=0 -> 15, event +5 -> end 20.
        AbyssRoutePlan planLegacy = AbyssRoutePlanner.Plan(MakeLinearPlan(
            MakeTelemetry(erosion: 50, has30024: true, hasBlue5: true, riseDelta: -10, fallDelta: 10, hasResolvedModifiers: false)));
        Assert.True(planLegacy.IsFeasible);
        Assert.Equal(20, planLegacy.EndErosion);

        // Progressive (-3, 3): cleanse 33 (50 -> 17), battle max(0, 5-3)=2 -> 19, event +7 -> end 26.
        AbyssRoutePlan planProgLv2 = AbyssRoutePlanner.Plan(MakeLinearPlan(
            MakeTelemetry(erosion: 50, riseDelta: -3, fallDelta: 3, hasResolvedModifiers: true)));
        Assert.True(planProgLv2.IsFeasible);
        Assert.Equal(26, planProgLv2.EndErosion);
    }

    [Fact]
    public void PickFallbackRecoveryChoice_UsesResolvedErosionDeltasAndRespectsExplicitZero()
    {
        // At hp=31.0, erosion=72:
        // rest risk = (35/61)^2 + (30/28)^2 = 1.4772
        // cleanse(30) risk = (35/31)^2 + (30/58)^2 = 1.5423 -> rest
        // cleanse(35) risk = (35/31)^2 + (30/63)^2 = 1.5015 -> rest
        // cleanse(40) risk = (35/31)^2 + (30/68)^2 = 1.4694 -> cleanse
        Assert.Equal("cleanse", AbyssRoutePlanner.PickFallbackRecoveryChoice(
            MakeTelemetry(hp: 31.0, erosion: 72, has30024: true, hasBlue5: true, riseDelta: -10, fallDelta: 10, hasResolvedModifiers: true)));
        Assert.Equal("rest", AbyssRoutePlanner.PickFallbackRecoveryChoice(
            MakeTelemetry(hp: 31.0, erosion: 72, has30024: true, hasBlue5: true, riseDelta: 0, fallDelta: 0, hasResolvedModifiers: true)));
        Assert.Equal("rest", AbyssRoutePlanner.PickFallbackRecoveryChoice(
            MakeTelemetry(hp: 31.0, erosion: 72, has30024: true, hasResolvedModifiers: false)));

        // At hp=31.5, erosion=72:
        // rest risk = (35/61.5)^2 + (30/28)^2 = 1.4718
        // cleanse(30) risk = (35/31.5)^2 + (30/58)^2 = 1.5021 -> rest
        // cleanse(35) risk = (35/31.5)^2 + (30/63)^2 = 1.4613 -> cleanse
        Assert.Equal("cleanse", AbyssRoutePlanner.PickFallbackRecoveryChoice(
            MakeTelemetry(hp: 31.5, erosion: 72, has30024: true, hasResolvedModifiers: false)));
        Assert.Equal("rest", AbyssRoutePlanner.PickFallbackRecoveryChoice(
            MakeTelemetry(hp: 31.5, erosion: 72, has30024: true, hasBlue5: true, riseDelta: 0, fallDelta: 0, hasResolvedModifiers: true)));
    }

    [Fact]
    public void PickFallbackEventOption_UsesResolvedErosionDeltasAndProgressiveParams()
    {
        var battleOpt = new AbyssEventOptionSnapshot
        {
            PartId = 1,
            SlotIndex = 0,
            TargetType1 = AbyssRoutePlanner.TargetTypeBattle,
            IsSelectable = true
        };
        var calmOpt = new AbyssEventOptionSnapshot
        {
            PartId = 2,
            SlotIndex = 1,
            TargetType1 = AbyssRoutePlanner.TargetTypeErosionHeal,
            Param1 = 10,
            IsSelectable = true
        };
        var battleOptions = new[] { battleOpt, calmOpt };

        // erosion=95: battle survives only if battleGain < 5 (i.e. riseDelta < 0).
        Assert.Same(battleOpt, AbyssRoutePlanner.PickFallbackEventOption(
            battleOptions,
            MakeTelemetry(erosion: 95, has30024: true, hasBlue5: true, riseDelta: -10, fallDelta: 10, hasResolvedModifiers: true)));
        Assert.Same(calmOpt, AbyssRoutePlanner.PickFallbackEventOption(
            battleOptions,
            MakeTelemetry(erosion: 95, has30024: true, hasBlue5: true, riseDelta: 0, fallDelta: 0, hasResolvedModifiers: true)));
        Assert.Same(battleOpt, AbyssRoutePlanner.PickFallbackEventOption(
            battleOptions,
            MakeTelemetry(erosion: 95, has30024: true, hasResolvedModifiers: false)));

        // Progressive erosion delta check on TargetTypeErosion (+10):
        // At erosion=92, (-3, 3) -> 92+7=99 survives; (-1, 1) -> 92+9=101 pruned.
        var erosionTenOpt = new AbyssEventOptionSnapshot
        {
            PartId = 3,
            SlotIndex = 0,
            TargetType1 = AbyssRoutePlanner.TargetTypeErosion,
            Param1 = 10,
            IsSelectable = true
        };
        Assert.Same(erosionTenOpt, AbyssRoutePlanner.PickFallbackEventOption(
            new[] { erosionTenOpt },
            MakeTelemetry(erosion: 92, riseDelta: -3, fallDelta: 3, hasResolvedModifiers: true)));
        Assert.Null(AbyssRoutePlanner.PickFallbackEventOption(
            new[] { erosionTenOpt },
            MakeTelemetry(erosion: 92, riseDelta: -1, fallDelta: 1, hasResolvedModifiers: true)));
    }

    [Fact]
    public void PickFallbackTreasureOption_UsesResolvedErosionDeltasAndProgressiveParams()
    {
        var keyOpt = new AbyssEventOptionSnapshot
        {
            PartId = 1,
            SlotIndex = 0,
            TargetType1 = AbyssRoutePlanner.TargetTypeTreasureKeyUsed,
            Param1 = 1,
            IsSelectable = true
        };
        var hpOpt = new AbyssEventOptionSnapshot
        {
            PartId = 2,
            SlotIndex = 1,
            TargetType1 = AbyssRoutePlanner.TargetTypeDamage,
            Param1 = 800,
            IsSelectable = true
        };
        var erosionOpt = new AbyssEventOptionSnapshot
        {
            PartId = 3,
            SlotIndex = 2,
            TargetType1 = AbyssRoutePlanner.TargetTypeErosion,
            Param1 = 10,
            IsSelectable = true
        };
        var options = new[] { keyOpt, hpOpt, erosionOpt };

        // keys=0, hp=100, erosion=90:
        // hpOpt: hp=20, erosion=90 -> risk = (35/20)^2 + (30/10)^2 = 12.0625
        // (-10, 10): erosionOpt -> 90+0=90 -> risk = 0.1225 + 9 = 9.1225 < 12.0625 -> picks erosionOpt
        // (0, 0): erosionOpt -> 90+10=100 pruned -> picks hpOpt
        // legacy (-5, 5): erosionOpt -> 90+5=95 -> risk = 0.1225 + 36 = 36.1225 > 12.0625 -> picks hpOpt
        Assert.Same(erosionOpt, AbyssRoutePlanner.PickFallbackTreasureOption(
            options,
            MakeTelemetry(erosion: 90, keys: 0, has30024: true, hasBlue5: true, riseDelta: -10, fallDelta: 10, hasResolvedModifiers: true)));
        Assert.Same(hpOpt, AbyssRoutePlanner.PickFallbackTreasureOption(
            options,
            MakeTelemetry(erosion: 90, keys: 0, has30024: true, hasBlue5: true, riseDelta: 0, fallDelta: 0, hasResolvedModifiers: true)));
        Assert.Same(hpOpt, AbyssRoutePlanner.PickFallbackTreasureOption(
            options,
            MakeTelemetry(erosion: 90, keys: 0, has30024: true, hasResolvedModifiers: false)));

        // Progressive check: erosion=92, severe hpOpt (99% dmg -> risk > 1239) vs erosionOpt (+10).
        var severeHpOpt = new AbyssEventOptionSnapshot
        {
            PartId = 4,
            SlotIndex = 1,
            TargetType1 = AbyssRoutePlanner.TargetTypeDamage,
            Param1 = 990,
            IsSelectable = true
        };
        var progOptions = new[] { keyOpt, severeHpOpt, erosionOpt };
        // (-3, 3): 92+7=99 -> risk = 0.1225 + 900 = 900.1225 < 1239 -> picks erosionOpt
        // (-1, 1): 92+9=101 pruned -> picks severeHpOpt
        Assert.Same(erosionOpt, AbyssRoutePlanner.PickFallbackTreasureOption(
            progOptions,
            MakeTelemetry(erosion: 92, keys: 0, riseDelta: -3, fallDelta: 3, hasResolvedModifiers: true)));
        Assert.Same(severeHpOpt, AbyssRoutePlanner.PickFallbackTreasureOption(
            progOptions,
            MakeTelemetry(erosion: 92, keys: 0, riseDelta: -1, fallDelta: 1, hasResolvedModifiers: true)));
    }

    [Fact]
    public void CodePickDecisionFactories_PopulateExpectedFields()
    {
        AbyssCodePickDecision wait = AbyssCodePickDecision.Wait("等待动画");
        Assert.Equal(AbyssCodeDecisionKind.Wait, wait.DecisionKind);
        Assert.False(wait.ShouldPause);
        Assert.Null(wait.SelectedIndex);
        Assert.Equal("等待动画", wait.Reason);
        Assert.Equal("等待动画", wait.Summary);

        AbyssCodePickDecision pause = AbyssCodePickDecision.Pause("手动暂停");
        Assert.Equal(AbyssCodeDecisionKind.Pause, pause.DecisionKind);
        Assert.True(pause.ShouldPause);
        Assert.Null(pause.SelectedIndex);
        Assert.Equal("手动暂停", pause.Reason);
        Assert.Equal("手动暂停", pause.Summary);

        AbyssCodePickDecision select = AbyssCodePickDecision.Select(1, "选择第2项");
        Assert.Equal(AbyssCodeDecisionKind.Select, select.DecisionKind);
        Assert.False(select.ShouldPause);
        Assert.Equal(1, select.SelectedIndex);
        Assert.Equal("选择第2项", select.Reason);
        Assert.Equal("选择第2项", select.Summary);

        AbyssCodePickDecision upgrade = AbyssCodePickDecision.Upgrade(2, 30024, "升级侵蚀减缓", netGain: 12.5, powerDelta: 150);
        Assert.Equal(AbyssCodeDecisionKind.Upgrade, upgrade.DecisionKind);
        Assert.False(upgrade.ShouldPause);
        Assert.Equal(2, upgrade.SelectedIndex);
        Assert.Equal(30024, upgrade.SelectedCodeId);
        Assert.False(upgrade.RequiresReplace);
        Assert.Equal(12.5, upgrade.NetGain);
        Assert.Equal(150, upgrade.PowerDelta);
        Assert.Equal("升级侵蚀减缓", upgrade.Summary);

        AbyssCodePickDecision replace = AbyssCodePickDecision.Replace(0, 30024, 10001, 1, 3, "替换低价值代码", netGain: 8.0, powerDelta: 90);
        Assert.Equal(AbyssCodeDecisionKind.Replace, replace.DecisionKind);
        Assert.False(replace.ShouldPause);
        Assert.Equal(0, replace.SelectedIndex);
        Assert.Equal(30024, replace.SelectedCodeId);
        Assert.Equal(10001, replace.ReplaceRemoveCodeId);
        Assert.Equal(1, replace.ReplaceRemoveTabIndex);
        Assert.Equal(3, replace.ReplaceRemoveModelIndex);
        Assert.True(replace.RequiresReplace);
        Assert.Equal(8.0, replace.NetGain);
        Assert.Equal(90, replace.PowerDelta);
        Assert.Equal("替换低价值代码", replace.Summary);

        AbyssCodePickDecision replaceTarget = AbyssCodePickDecision.ReplaceTarget(30024, 10002, 2, 4, "替换目标");
        Assert.Equal(AbyssCodeDecisionKind.Replace, replaceTarget.DecisionKind);
        Assert.False(replaceTarget.ShouldPause);
        Assert.Null(replaceTarget.SelectedIndex);
        Assert.Equal(30024, replaceTarget.SelectedCodeId);
        Assert.Equal(10002, replaceTarget.ReplaceRemoveCodeId);
        Assert.Equal(2, replaceTarget.ReplaceRemoveTabIndex);
        Assert.Equal(4, replaceTarget.ReplaceRemoveModelIndex);
        Assert.True(replaceTarget.RequiresReplace);
        Assert.Equal("替换目标", replaceTarget.Summary);

        AbyssCodePickDecision reroll = AbyssCodePickDecision.Reroll("重随候选");
        Assert.Equal(AbyssCodeDecisionKind.Reroll, reroll.DecisionKind);
        Assert.False(reroll.ShouldPause);
        Assert.Null(reroll.SelectedIndex);
        Assert.Equal("重随候选", reroll.Summary);

        AbyssCodePickDecision decline = AbyssCodePickDecision.Decline("放弃代码");
        Assert.Equal(AbyssCodeDecisionKind.Decline, decline.DecisionKind);
        Assert.False(decline.ShouldPause);
        Assert.Null(decline.SelectedIndex);
        Assert.Equal("放弃代码", decline.Summary);

        IAbyssCodePicker legacyPicker = new PauseForManualCodePicker();
        AbyssCodePickDecision defaultReplace = legacyPicker.PickReplaceTarget(new AbyssCodeReplaceContext());
        Assert.Equal(AbyssCodeDecisionKind.Pause, defaultReplace.DecisionKind);
        Assert.True(defaultReplace.ShouldPause);
        Assert.Equal("未配置替换目标选择器", defaultReplace.Reason);
    }
}

using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public sealed class SoftBarrierRiskTests
{
    [Fact]
    public void ComputeRequiredAliveCount_UsesMinThreeOrInitialAlive()
    {
        Assert.Equal(0, SoftBarrierRisk.ComputeRequiredAliveCount(0));
        Assert.Equal(0, SoftBarrierRisk.ComputeRequiredAliveCount(-1));
        Assert.Equal(1, SoftBarrierRisk.ComputeRequiredAliveCount(1));
        Assert.Equal(2, SoftBarrierRisk.ComputeRequiredAliveCount(2));
        Assert.Equal(3, SoftBarrierRisk.ComputeRequiredAliveCount(3));
        Assert.Equal(3, SoftBarrierRisk.ComputeRequiredAliveCount(4));
        Assert.Equal(3, SoftBarrierRisk.ComputeRequiredAliveCount(5));
    }

    [Fact]
    public void IsStatePruned_PrunesAtMaxErosionOrTooFewAlive()
    {
        Assert.True(SoftBarrierRisk.IsStatePruned(new[] { 100.0, 100.0, 100.0, 100.0 }, 100, 3));
        Assert.True(SoftBarrierRisk.IsStatePruned(new[] { 100.0, 100.0, 100.0, 100.0 }, 105, 3));
        Assert.True(SoftBarrierRisk.IsStatePruned(new[] { 100.0, 50.0, 0.0, 0.0 }, 20, 3));
        Assert.False(SoftBarrierRisk.IsStatePruned(new[] { 100.0, 50.0, 1.0, 0.0 }, 99, 3));
        Assert.True(SoftBarrierRisk.IsStatePruned(new[] { 100.0, 50.0, 0.0 }, 0, 3));
        Assert.True(SoftBarrierRisk.IsStatePruned(new[] { 50.0 }, 10, 0));
    }

    [Fact]
    public void ApplyUniformHpDeltaPercent_DoesNotReviveDeadAndClampsAlive()
    {
        var hps = new[] { 100.0, 85.0, 20.0, 0.0 };
        SoftBarrierRisk.ApplyUniformHpDeltaPercent(hps, 30.0);
        Assert.Equal(new[] { 100.0, 100.0, 50.0, 0.0 }, hps);

        SoftBarrierRisk.ApplyUniformHpDeltaPercent(hps, -60.0);
        Assert.Equal(new[] { 40.0, 40.0, 0.0, 0.0 }, hps);

        // Once dead, heal cannot revive the member.
        SoftBarrierRisk.ApplyUniformHpDeltaPercent(hps, 50.0);
        Assert.Equal(new[] { 90.0, 90.0, 0.0, 0.0 }, hps);
    }

    [Fact]
    public void ComputeRisk_MatchesFormulaUsingTopKAlive()
    {
        double risk = SoftBarrierRisk.ComputeRisk(new[] { 10.0, 70.0, 35.0, 70.0 }, 70, 3, 100);
        // Top 3 alive: 70, 70, 35.
        double expectedHp = (1.0 / 3.0) * (
            Math.Pow(35.0 / 70.0, 2.0) +
            Math.Pow(35.0 / 70.0, 2.0) +
            Math.Pow(35.0 / 35.0, 2.0));
        double expectedErosion = Math.Pow(30.0 / (100 - 70), 2.0);
        Assert.Equal(expectedHp + expectedErosion, risk, 10);
    }

    [Fact]
    public void ComputeRisk_ReturnsPositiveInfinityWhenPruned()
    {
        Assert.True(double.IsPositiveInfinity(SoftBarrierRisk.ComputeRisk(new[] { 80.0, 80.0, 80.0 }, 100, 3)));
        Assert.True(double.IsPositiveInfinity(SoftBarrierRisk.ComputeRisk(new[] { 80.0, 80.0, 0.0 }, 20, 3)));
    }

    [Theory]
    [InlineData(90.0, 50.0, "cleanse")] // Healthy + mid erosion -> cleanse
    [InlineData(35.0, 70.0, "cleanse")] // 35/70 -> slight cleanse
    [InlineData(30.0, 65.0, "rest")]    // 30/65 -> rest
    [InlineData(30.0, 80.0, "cleanse")] // 30/80 -> cleanse
    [InlineData(60.0, 10.0, "rest")]    // 60/10 -> rest
    public void RecoveryComparison_FollowsExpectedSmoothBehaviorTable(double hp, double erosion, string expectedWinner)
    {
        var restHps = new[] { hp, hp, hp, hp };
        SoftBarrierRisk.ApplyUniformHpDeltaPercent(restHps, 30.0);
        double restRisk = SoftBarrierRisk.ComputeRisk(restHps, (int)erosion, 3);

        var cleanseHps = new[] { hp, hp, hp, hp };
        double cleanseRisk = SoftBarrierRisk.ComputeRisk(cleanseHps, Math.Max(0, (int)erosion - 30), 3);

        string actualWinner = cleanseRisk < restRisk ? "cleanse" : "rest";
        Assert.Equal(expectedWinner, actualWinner);
    }

    [Theory]
    [InlineData(80.0, 60, 20.0, 20, "damage")]  // High HP + high erosion -> take damage
    [InlineData(45.0, 40, 20.0, 20, "erosion")] // Low HP + low erosion -> take erosion
    public void DamageVsErosionComparison_FollowsExpectedSmoothBehaviorTable(
        double hp,
        int erosion,
        double damageDelta,
        int erosionDelta,
        string expectedWinner)
    {
        var dmgHps = new[] { hp, hp, hp, hp };
        SoftBarrierRisk.ApplyUniformHpDeltaPercent(dmgHps, -damageDelta);
        double damageRisk = SoftBarrierRisk.ComputeRisk(dmgHps, erosion, 3);

        var erosionHps = new[] { hp, hp, hp, hp };
        double erosionRisk = SoftBarrierRisk.ComputeRisk(erosionHps, erosion + erosionDelta, 3);

        string actualWinner = damageRisk < erosionRisk ? "damage" : "erosion";
        Assert.Equal(expectedWinner, actualWinner);
    }

    [Fact]
    public void ComputePathRisk_WeightsEndAndPreBattleRiskOnlyWhenHasBattle()
    {
        Assert.Equal(2.0, SoftBarrierRisk.ComputePathRisk(2.0, 10.0, hasBattle: false), 10);
        Assert.Equal(0.6 * 2.0 + 0.4 * 5.0, SoftBarrierRisk.ComputePathRisk(2.0, 5.0, hasBattle: true), 10);
    }
}

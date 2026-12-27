using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public static class SoftBarrierRisk
{
    public const double HpAnchor = 35.0;
    public const double ErosionMarginAnchor = 30.0;
    public const double Power = 2.0;
    public const double EndRiskWeight = 0.6;
    public const double MaxPreBattleRiskWeight = 0.4;

    public static int ComputeRequiredAliveCount(int initialAliveCount) =>
        initialAliveCount <= 0 ? 0 : Math.Min(3, initialAliveCount);

    public static bool IsStatePruned(
        IReadOnlyList<double> hps,
        int erosion,
        int requiredAliveCount,
        int? maxErosion = AbyssNavHelpers.Nether1MaxErosionPoint)
    {
        if (hps == null || requiredAliveCount <= 0 || (maxErosion.HasValue && erosion >= maxErosion.Value))
        {
            return true;
        }

        int aliveCount = 0;
        for (int i = 0; i < hps.Count; i++)
        {
            if (hps[i] > 0.0)
            {
                aliveCount++;
                if (aliveCount >= requiredAliveCount)
                {
                    return false;
                }
            }
        }

        return true;
    }

    public static void ApplyUniformHpDeltaPercent(double[] hps, double deltaPercent)
    {
        if (hps == null)
        {
            return;
        }

        for (int i = 0; i < hps.Length; i++)
        {
            if (hps[i] > 0.0)
            {
                hps[i] = Math.Clamp(hps[i] + deltaPercent, 0.0, 100.0);
            }
            else if (hps[i] < 0.0 || double.IsNaN(hps[i]))
            {
                hps[i] = 0.0;
            }
        }
    }

    public static double ComputeRisk(
        IReadOnlyList<double> hps,
        int erosion,
        int requiredAliveCount,
        int? maxErosion = AbyssNavHelpers.Nether1MaxErosionPoint)
    {
        if (IsStatePruned(hps, erosion, requiredAliveCount, maxErosion))
        {
            return double.PositiveInfinity;
        }

        int count = hps.Count;
        Span<double> alive = count <= 16 ? stackalloc double[count] : new double[count];
        int aliveCount = 0;
        for (int i = 0; i < count; i++)
        {
            double hp = hps[i];
            if (hp > 0.0)
            {
                alive[aliveCount++] = hp;
            }
        }

        alive.Slice(0, aliveCount).Sort();

        double hpSum = 0.0;
        for (int i = aliveCount - requiredAliveCount; i < aliveCount; i++)
        {
            double ratio = HpAnchor / alive[i];
            hpSum += Math.Pow(ratio, Power);
        }

        double hpTerm = hpSum / requiredAliveCount;
        // Nether2 has no erosion barrier. Keep HP risk and track erosion separately.
        if (!maxErosion.HasValue)
        {
            return hpTerm;
        }

        double erosionMargin = maxErosion.Value - erosion;
        double erosionTerm = Math.Pow(ErosionMarginAnchor / erosionMargin, Power);
        return hpTerm + erosionTerm;
    }

    public static double ComputePathRisk(double endRisk, double maxPreBattleRisk, bool hasBattle) =>
        hasBattle ? (EndRiskWeight * endRisk + MaxPreBattleRiskWeight * maxPreBattleRisk) : endRisk;
}

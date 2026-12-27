using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public sealed class AbyssMapSnapshotCacheTests
{
    private static AbyssMapSnapshot MakeAvailableMap(
        AbyssMode mode = AbyssMode.Nether1,
        int floorLevel = 92,
        string nodeKey = "92:1001",
        int aliveCount = 5) => new()
    {
        Available = true,
        Mode = mode,
        FloorLevel = floorLevel,
        CurrentNodeKey = nodeKey,
        StartFloorLevel = 91,
        MaxTotalFloorSize = 10,
        VisitedNodeKeys = new() { "91:1000" },
        Telemetry = new AbyssTelemetrySnapshot
        {
            FloorLevel = floorLevel,
            ErosionPoint = 35,
            AliveCount = aliveCount,
            PartyMembers = new()
            {
                new AbyssPartyMemberSnapshot { PartyIndex = 0, CharacterId = 101, IsAlive = true, HpPercent = 90 }
            }
        },
        Nodes = new()
        {
            new AbyssMapNodeSnapshot
            {
                NodeKey = nodeKey,
                FloorLevel = floorLevel,
                NodeType = AbyssNodeType.Battle,
                IsCurrent = true
            }
        },
        Plan = new AbyssRoutePlan
        {
            Available = true,
            Mode = mode,
            IsFeasible = true,
            PathNodeKeys = new() { nodeKey, "93:1002" }
        }
    };

    private static AbyssMapSnapshot MakeUnavailableMap(
        AbyssMode mode = AbyssMode.Nether1,
        string error = "未找到深渊地图实例（请先进入深渊地图）") => new()
    {
        Available = false,
        Mode = mode,
        Error = error,
        Telemetry = new AbyssTelemetrySnapshot
        {
            AliveCount = 0
        }
    };

    [Theory]
    [InlineData("Nether", false, false, false, false, false, true)]
    [InlineData("ExplorarionNetherResult", false, false, false, false, false, true)]
    [InlineData("ExplorationNetherResult", false, false, false, false, false, true)]
    [InlineData("Home", true, false, false, false, false, true)]
    [InlineData("ExplorationBattle", false, true, false, false, false, true)]
    [InlineData("ExplorationBattle", false, false, true, false, false, true)]
    [InlineData("ExplorationBattle", false, false, false, false, true, true)]
    [InlineData("ExplorationBattle", false, false, false, true, true, false)]
    [InlineData("ExplorationBattle", false, false, false, false, false, false)]
    [InlineData("Exploration", false, false, false, false, true, true)]
    [InlineData("Exploration", false, false, false, true, true, false)]
    [InlineData("Exploration", false, false, false, false, false, false)]
    [InlineData("", false, false, false, false, true, true)]
    [InlineData("   ", false, false, false, false, true, true)]
    [InlineData("", false, false, false, true, true, false)]
    [InlineData("", false, false, false, false, false, false)]
    [InlineData("Home", false, false, false, false, true, false)]
    [InlineData("NetherTop", false, false, false, false, true, false)]
    [InlineData("QuestSelect", false, false, false, false, true, false)]
    [InlineData("Shop", false, false, false, false, true, false)]
    [InlineData("Party", false, false, false, false, true, false)]
    [InlineData("IdleExploration", false, false, false, false, true, false)]
    [InlineData("DisasterTop", false, false, false, false, true, false)]
    [InlineData("ExplorationResult", false, false, false, false, true, false)]
    public void IsInAbyss_ClassifiesScenesAndSignals(
        string scene,
        bool inNetherMap,
        bool isNetherBattleActive,
        bool isAbyssSlBusy,
        bool isNonNetherBattleActive,
        bool hasCachedSnapshot,
        bool expected)
    {
        bool actual = AbyssMapSnapshotCache.IsInAbyss(
            scene,
            inNetherMap,
            isNetherBattleActive,
            isAbyssSlBusy,
            isNonNetherBattleActive,
            hasCachedSnapshot);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Update_RetainsLastSnapshotWhileInAbyss_AndClearsOnLeave()
    {
        var cache = new AbyssMapSnapshotCache();
        AbyssMapSnapshot first = MakeAvailableMap(AbyssMode.Nether1, floorLevel: 92, nodeKey: "92:1001");

        AbyssMapSnapshot r1 = cache.Update(
            AbyssMode.Nether1,
            first,
            activeSceneName: "Nether",
            isInNetherMapScene: true,
            isNetherBattleActive: false,
            isAbyssSlBusy: false,
            isNonNetherBattleActive: false,
            out bool left1);

        Assert.False(left1);
        Assert.Same(first, r1);
        Assert.True(cache.HasAnySnapshot);

        // Full SL cycle without a live map instance: loading -> battle -> teardown -> map reload.
        AbyssMapSnapshot unavailable = MakeUnavailableMap(AbyssMode.Nether1);

        AbyssMapSnapshot duringLoad = cache.Update(
            AbyssMode.Nether1, unavailable, "", false, false, false, false, out bool leftLoad);
        Assert.False(leftLoad);
        Assert.Same(first, duringLoad);

        AbyssMapSnapshot duringBattleLoading = cache.Update(
            AbyssMode.Nether1, unavailable, "ExplorationBattle", false, false, false, false, out bool leftBattleLoad);
        Assert.False(leftBattleLoad);
        Assert.Same(first, duringBattleLoading);

        AbyssMapSnapshot duringBattle = cache.Update(
            AbyssMode.Nether1, unavailable, "ExplorationBattle", false, true, false, false, out bool leftBattle);
        Assert.False(leftBattle);
        Assert.Same(first, duringBattle);

        AbyssMapSnapshot duringSlTeardown = cache.Update(
            AbyssMode.Nether1, unavailable, "ExplorationBattle", false, false, true, false, out bool leftSl);
        Assert.False(leftSl);
        Assert.Same(first, duringSlTeardown);

        AbyssMapSnapshot duringResult = cache.Update(
            AbyssMode.Nether1, unavailable, "ExplorarionNetherResult", false, false, false, false, out bool leftResult);
        Assert.False(leftResult);
        Assert.Same(first, duringResult);

        AbyssMapSnapshot duringMapReload = cache.Update(
            AbyssMode.Nether1, unavailable, "Nether", true, false, false, false, out bool leftReload);
        Assert.False(leftReload);
        Assert.Same(first, duringMapReload);

        // Fresh available snapshot replaces cached one.
        AbyssMapSnapshot second = MakeAvailableMap(AbyssMode.Nether1, floorLevel: 93, nodeKey: "93:1002");
        AbyssMapSnapshot afterReload = cache.Update(
            AbyssMode.Nether1, second, "Nether", true, false, false, false, out bool leftAfterReload);
        Assert.False(leftAfterReload);
        Assert.Same(second, afterReload);

        // Leaving abyss clears all cached snapshots and emits leftAbyss once.
        AbyssMapSnapshot onHome = cache.Update(
            AbyssMode.Nether1, unavailable, "Home", false, false, false, false, out bool leftHome);
        Assert.True(leftHome);
        Assert.Same(unavailable, onHome);
        Assert.False(cache.HasAnySnapshot);
        Assert.False(cache.TryGet(AbyssMode.Nether1, out _));

        // Staying outside abyss does not emit leftAbyss again.
        AbyssMapSnapshot stillHome = cache.Update(
            AbyssMode.Nether1, unavailable, "Home", false, false, false, false, out bool leftAgain);
        Assert.False(leftAgain);
        Assert.Same(unavailable, stillHome);
    }

    [Fact]
    public void Update_RetainsPreviousSnapshotWhenFreshSnapshotIsAvailableWithNoNodes()
    {
        var cache = new AbyssMapSnapshotCache();
        AbyssMapSnapshot valid = MakeAvailableMap(AbyssMode.Nether2, floorLevel: 12, nodeKey: "12:200");
        cache.Update(AbyssMode.Nether2, valid, "Nether", true, false, false, false, out _);

        var emptyAvailable = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether2,
            FloorLevel = 12,
            Nodes = new()
        };

        AbyssMapSnapshot result = cache.Update(
            AbyssMode.Nether2, emptyAvailable, "Nether", true, false, false, false, out bool left);

        Assert.False(left);
        Assert.Same(valid, result);
    }

    [Fact]
    public void Update_DoesNotLeakSnapshotAcrossModes()
    {
        var cache = new AbyssMapSnapshotCache();
        AbyssMapSnapshot nether1 = MakeAvailableMap(AbyssMode.Nether1, floorLevel: 92, nodeKey: "92:1001");
        cache.Update(AbyssMode.Nether1, nether1, "Nether", true, false, false, false, out _);

        AbyssMapSnapshot nether2Unavailable = MakeUnavailableMap(AbyssMode.Nether2, "未找到第二深渊地图实例");
        AbyssMapSnapshot result = cache.Update(
            AbyssMode.Nether2, nether2Unavailable, "ExplorationBattle", false, true, false, false, out bool left);

        Assert.False(left);
        Assert.Same(nether2Unavailable, result);
        Assert.True(cache.TryGet(AbyssMode.Nether1, out AbyssMapSnapshot? kept1));
        Assert.Same(nether1, kept1);
    }

    [Fact]
    public void Update_DoesNotStoreSnapshotWhenOutsideAbyss()
    {
        var cache = new AbyssMapSnapshotCache();
        AbyssMapSnapshot stale = MakeAvailableMap(AbyssMode.Nether1, floorLevel: 92, nodeKey: "92:1001");

        cache.Update(AbyssMode.Nether1, stale, "Home", false, false, false, false, out bool left);

        Assert.False(left);
        Assert.False(cache.HasAnySnapshot);
        Assert.False(cache.TryGet(AbyssMode.Nether1, out _));
    }

    [Fact]
    public void ClearIfLeftAbyss_ClearsImmediatelyOnNetherTopAndNonNetherBattle()
    {
        var cache = new AbyssMapSnapshotCache();
        AbyssMapSnapshot valid = MakeAvailableMap(AbyssMode.Nether1);
        cache.Update(AbyssMode.Nether1, valid, "Nether", true, false, false, false, out _);

        bool stillInBattle = cache.ClearIfLeftAbyss(
            "ExplorationBattle",
            isInNetherMapScene: false,
            isNetherBattleActive: true,
            isAbyssSlBusy: false,
            isNonNetherBattleActive: false,
            out bool leftBattle);
        Assert.True(stillInBattle);
        Assert.False(leftBattle);
        Assert.True(cache.HasAnySnapshot);

        bool inNetherTop = cache.ClearIfLeftAbyss(
            "NetherTop",
            isInNetherMapScene: false,
            isNetherBattleActive: false,
            isAbyssSlBusy: false,
            isNonNetherBattleActive: false,
            out bool leftToTop);
        Assert.False(inNetherTop);
        Assert.True(leftToTop);
        Assert.False(cache.HasAnySnapshot);

        cache.Update(AbyssMode.Nether1, valid, "Nether", true, false, false, false, out _);
        bool inNonNetherBattle = cache.ClearIfLeftAbyss(
            "ExplorationBattle",
            isInNetherMapScene: false,
            isNetherBattleActive: false,
            isAbyssSlBusy: false,
            isNonNetherBattleActive: true,
            out bool leftToNonNether);
        Assert.False(inNonNetherBattle);
        Assert.True(leftToNonNether);
        Assert.False(cache.HasAnySnapshot);
    }

    [Fact]
    public void Clear_RemovesCachedSnapshotsAndResetsPresence()
    {
        var cache = new AbyssMapSnapshotCache();
        AbyssMapSnapshot valid = MakeAvailableMap(AbyssMode.Nether1);
        cache.Update(AbyssMode.Nether1, valid, "Nether", true, false, false, false, out _);

        cache.Clear();

        Assert.False(cache.HasAnySnapshot);
        Assert.False(cache.TryGet(AbyssMode.Nether1, out _));
        cache.ClearIfLeftAbyss("Home", false, false, false, false, out bool left);
        Assert.False(left);
    }
}

using IfYouGazeLongIntoAbyss3.Loot.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Loot;

public class LootItemClassifierTests
{
    [Theory]
    [InlineData(110, 4, LootSourceKind.Nether1)]
    [InlineData(111, 4, LootSourceKind.Nether2)]
    [InlineData(5, 1, LootSourceKind.EncounterQuest)]
    [InlineData(4, 2, LootSourceKind.DisasterQuest)]
    [InlineData(102, 2, LootSourceKind.DisasterQuest)]
    [InlineData(2, 1, LootSourceKind.ChapterQuest)]
    [InlineData(3, 1, LootSourceKind.ChapterQuest)]
    [InlineData(6, 1, LootSourceKind.UnionRequest)]
    [InlineData(100, 3, LootSourceKind.EventQuest)]
    [InlineData(101, 1, LootSourceKind.EventQuest)]
    [InlineData(108, 2, LootSourceKind.EventQuest)]
    [InlineData(999, 4, LootSourceKind.Nether1)]
    [InlineData(999, 1, LootSourceKind.Other)]
    public void FromQuestType_MapsKnownAndFallbackSources(int questType, int stageType, LootSourceKind expected)
    {
        Assert.Equal(expected, LootSourceClassifier.FromQuestType(questType, stageType));
    }

    [Theory]
    [InlineData(LootSourceKind.Nether1, true)]
    [InlineData(LootSourceKind.Nether2, true)]
    [InlineData(LootSourceKind.EncounterQuest, false)]
    [InlineData(LootSourceKind.DisasterQuest, false)]
    [InlineData(LootSourceKind.ChapterQuest, false)]
    [InlineData(LootSourceKind.UnionRequest, false)]
    [InlineData(LootSourceKind.EventQuest, false)]
    [InlineData(LootSourceKind.Other, false)]
    [InlineData(LootSourceKind.Unknown, false)]
    public void IsNetherSource_ReturnsTrueOnlyForNether1AndNether2(LootSourceKind source, bool expected)
    {
        Assert.Equal(expected, LootSourceClassifier.IsNetherSource(source));
    }

    [Theory]
    [InlineData(0, LootBattleCategory.Unknown)]
    [InlineData(1, LootBattleCategory.Normal)]
    [InlineData(2, LootBattleCategory.Boss)]
    [InlineData(3, LootBattleCategory.MiniBoss)]
    [InlineData(4, LootBattleCategory.Event)]
    [InlineData(9, LootBattleCategory.Other)]
    public void FromRawNetherFloorType_MapsExpectedCategory(int rawType, LootBattleCategory expected)
    {
        Assert.Equal(expected, LootBattleCategoryMapper.FromRawNetherFloorType(rawType));
    }

    [Theory]
    [InlineData(31, 110001, true)]
    [InlineData(31, 210001, false)]
    [InlineData(30, 110001, false)]
    public void IsAppraisalLens_MatchesExactContentTypeAndId(int contentType, long contentId, bool expected)
    {
        Assert.Equal(expected, LootItemClassifier.IsAppraisalLens(contentType, contentId));
    }

    [Theory]
    [InlineData(31, 210001, null, true)]
    [InlineData(31, 210338, null, true)]
    [InlineData(31, 110001, null, false)]
    [InlineData(31, 200001, null, false)]
    [InlineData(30, 210001, null, false)]
    [InlineData(31, 110001, true, true)]
    [InlineData(31, 210001, false, false)]
    public void IsEquipmentBag_PrefersMasterFlagAndFallsBackToIdRange(
        int contentType,
        long contentId,
        bool? fromMaster,
        bool expected)
    {
        Assert.Equal(expected, LootItemClassifier.IsEquipmentBag(contentType, contentId, fromMaster));
    }

    [Theory]
    [InlineData(210001, 0)] // Rank3
    [InlineData(210021, 0)] // Rank3 SSR
    [InlineData(210101, 1)] // Rank4
    [InlineData(210121, 1)] // Rank4 SSR
    [InlineData(210201, 2)] // Rank5
    [InlineData(210221, 2)] // Rank5 SSR
    [InlineData(210301, 3)] // Eroded Rank5
    [InlineData(210338, 3)] // Eroded Rank5 LE max
    [InlineData(210401, 4)] // Rank6 R
    [InlineData(210413, 4)] // Rank6 SR
    [InlineData(210421, 4)] // Rank6 SSR
    [InlineData(210438, 4)] // Rank6 LE max
    [InlineData(210441, null)]
    [InlineData(210000, null)]
    [InlineData(110001, null)]
    [InlineData(200001, null)]
    public void InferBagRank_DecodesValidRange(long contentId, int? expectedRank)
    {
        bool isBag = contentId >= 210000;
        Assert.Equal(expectedRank, LootItemClassifier.InferBagRank(isBag, contentId));
    }

    [Theory]
    [InlineData(210001, LootRarity.R)]
    [InlineData(210011, LootRarity.SR)]
    [InlineData(210021, LootRarity.SSR)]
    [InlineData(210031, LootRarity.LE)]
    [InlineData(210121, LootRarity.SSR)]
    [InlineData(210221, LootRarity.SSR)]
    [InlineData(210321, LootRarity.SSR)]
    [InlineData(210338, LootRarity.LE)]
    [InlineData(210401, LootRarity.R)]
    [InlineData(210413, LootRarity.SR)]
    [InlineData(210421, LootRarity.SSR)]
    [InlineData(210438, LootRarity.LE)]
    [InlineData(210441, LootRarity.None)]
    public void ResolveEffectiveRarity_InfersBagRarityAcrossAllRanks(long contentId, LootRarity expected)
    {
        LootRarity actual = LootItemClassifier.ResolveEffectiveRarity(
            LootItemClassifier.NetherItemContentType,
            contentId,
            dropRarityLevel: 0,
            providerRarity: LootRarity.None,
            isEquipmentBag: true);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(0, "Rank3")]
    [InlineData(1, "Rank4")]
    [InlineData(2, "Rank5")]
    [InlineData(3, "浸食Rank5")]
    [InlineData(4, "Rank6")]
    [InlineData(5, "Rank7")]
    [InlineData(null, "")]
    public void FormatBagRankLabel_FormatsKnownAndFutureRanks(int? bagRank, string expected)
    {
        Assert.Equal(expected, LootItemClassifier.FormatBagRankLabel(bagRank));
    }

    [Fact]
    public void ResolveEffectiveRarity_HandlesLensErosionAndOtherItems()
    {
        Assert.Equal(
            LootRarity.SSR,
            LootItemClassifier.ResolveEffectiveRarity(31, 110001, 0, LootRarity.None, isEquipmentBag: false));

        Assert.Equal(
            LootRarity.LE,
            LootItemClassifier.ResolveEffectiveRarity(31, 200003, 0, LootRarity.None, isEquipmentBag: false));

        Assert.Equal(
            LootRarity.SR,
            LootItemClassifier.ResolveEffectiveRarity(30, 500, 3, LootRarity.SR, isEquipmentBag: false));

        Assert.Equal(
            LootRarity.SSR,
            LootItemClassifier.ResolveEffectiveRarity(30, 500, 3, LootRarity.None, isEquipmentBag: false));

        Assert.Equal(
            LootRarity.None,
            LootItemClassifier.ResolveEffectiveRarity(30, 500, 0, LootRarity.None, isEquipmentBag: false));
    }

    [Theory]
    [InlineData(210021, LootEquipmentType.OneHandSword)]
    [InlineData(210022, LootEquipmentType.GreatSword)]
    [InlineData(210023, LootEquipmentType.Fists)]
    [InlineData(210024, LootEquipmentType.Bow)]
    [InlineData(210025, LootEquipmentType.Gun)]
    [InlineData(210026, LootEquipmentType.Staff)]
    [InlineData(210027, LootEquipmentType.Grimoire)]
    [InlineData(210028, LootEquipmentType.Pickel)]
    [InlineData(210029, LootEquipmentType.Unknown)]
    [InlineData(210020, LootEquipmentType.Unknown)]
    public void ResolveEquipmentType_FallsBackToLastDigitMatchingDropTargets(
        long contentId,
        LootEquipmentType expected)
    {
        Assert.Equal(expected, LootItemClassifier.ResolveEquipmentType(true, contentId, fromMaster: null));
    }

    [Fact]
    public void ResolveEquipmentType_PrefersMasterValueAndReturnsNullForNonBag()
    {
        Assert.Null(LootItemClassifier.ResolveEquipmentType(false, 210021, LootEquipmentType.OneHandSword));
        Assert.Equal(
            LootEquipmentType.Accessory,
            LootItemClassifier.ResolveEquipmentType(true, 210021, LootEquipmentType.Accessory));
    }

    [Fact]
    public void BuildLedgerKey_MergesBagRanksAndIgnoresLocalizationNames()
    {
        var rank3Bag = new LootDropEntry
        {
            ContentType = 31,
            ContentId = 210021,
            Rarity = (int)LootRarity.SSR,
            IsEquipmentBag = true,
            EquipmentType = (int)LootEquipmentType.OneHandSword,
            BagRank = 0,
            Name = "謎の袋"
        };
        var rank5Bag = new LootDropEntry
        {
            ContentType = 31,
            ContentId = 210221,
            Rarity = (int)LootRarity.SSR,
            IsEquipmentBag = true,
            EquipmentType = (int)LootEquipmentType.OneHandSword,
            BagRank = 2,
            Name = "神秘装备袋"
        };
        var leSwordBag = new LootDropEntry
        {
            ContentType = 31,
            ContentId = 210231,
            Rarity = (int)LootRarity.LE,
            IsEquipmentBag = true,
            EquipmentType = (int)LootEquipmentType.OneHandSword,
            BagRank = 2
        };
        var ssrBowBag = new LootDropEntry
        {
            ContentType = 31,
            ContentId = 210224,
            Rarity = (int)LootRarity.SSR,
            IsEquipmentBag = true,
            EquipmentType = (int)LootEquipmentType.Bow,
            BagRank = 2
        };
        var lensJp = new LootDropEntry
        {
            ContentType = 31,
            ContentId = 110001,
            IsEquipmentBag = false,
            IsAppraisalLens = true,
            Name = "鑑定レンズ「装備」"
        };
        var lensZh = new LootDropEntry
        {
            ContentType = 31,
            ContentId = 110001,
            IsEquipmentBag = false,
            IsAppraisalLens = true,
            Name = "鉴定透镜"
        };

        Assert.Equal("bag:3:1010", LootItemClassifier.BuildLedgerKey(rank3Bag));
        Assert.Equal(LootItemClassifier.BuildLedgerKey(rank3Bag), LootItemClassifier.BuildLedgerKey(rank5Bag));
        Assert.NotEqual(LootItemClassifier.BuildLedgerKey(rank3Bag), LootItemClassifier.BuildLedgerKey(leSwordBag));
        Assert.NotEqual(LootItemClassifier.BuildLedgerKey(rank3Bag), LootItemClassifier.BuildLedgerKey(ssrBowBag));
        Assert.Equal("item:31:110001", LootItemClassifier.BuildLedgerKey(lensJp));
        Assert.Equal(LootItemClassifier.BuildLedgerKey(lensJp), LootItemClassifier.BuildLedgerKey(lensZh));
    }

    [Fact]
    public void ParseStageDetailDrops_ParsesDeduplicatesHandlesEmptyAndMalformed()
    {
        const string json = """
            {
              "drops": [
                {"sid": 1001, "content_type": 31, "content_id": 210221, "amount": 1, "rarity_level": 3, "is_rare_drop": 1},
                {"sid": 1001, "content_type": 31, "content_id": 210221, "amount": 1, "rarity_level": 3, "is_rare_drop": 1},
                {"sid": 0, "content_type": 165, "content_id": 0, "amount": 500, "rarity_level": 0, "is_rare_drop": false},
                {"sid": 0, "content_type": 165, "content_id": 0, "amount": 300, "rarity_level": 0, "is_rare_drop": true}
              ]
            }
            """;

        var drops = LootItemClassifier.ParseStageDetailDrops(json);

        Assert.Equal(3, drops.Count);
        Assert.Equal(1001, drops[0].Sid);
        Assert.Equal(31, drops[0].ContentType);
        Assert.Equal(210221, drops[0].ContentId);
        Assert.Equal(1, drops[0].Amount);
        Assert.Equal(3, drops[0].DropRarityLevel);
        Assert.True(drops[0].IsRareDrop);

        Assert.Equal(500, drops[1].Amount);
        Assert.False(drops[1].IsRareDrop);
        Assert.Equal(300, drops[2].Amount);
        Assert.True(drops[2].IsRareDrop);

        Assert.Empty(LootItemClassifier.ParseStageDetailDrops("{\"drops\":[]}"));
        Assert.Empty(LootItemClassifier.ParseStageDetailDrops("{\"enemies\":[]}"));
        Assert.Empty(LootItemClassifier.ParseStageDetailDrops("{not valid json"));
        Assert.Empty(LootItemClassifier.ParseStageDetailDrops(null));
    }

    private sealed class FakeMetadataLookup : IItemMetadataLookup
    {
        private readonly Dictionary<(int, long), ResolvedItemMetadata> _entries = new();
        public List<(int ContentType, long ContentId)> Queries { get; } = new();

        public void Add(int contentType, long contentId, ResolvedItemMetadata metadata) =>
            _entries[(contentType, contentId)] = metadata;

        public ResolvedItemMetadata Resolve(int contentType, long contentId, int dropRarityLevel)
        {
            Queries.Add((contentType, contentId));
            return _entries.TryGetValue((contentType, contentId), out ResolvedItemMetadata? meta)
                ? meta
                : new ResolvedItemMetadata(string.Empty, LootRarity.None);
        }
    }

    [Fact]
    public void ResolveWithAutoProbe_PrefersNetherItemWhenUnset()
    {
        var lookup = new FakeMetadataLookup();
        lookup.Add(31, 110001, new ResolvedItemMetadata("鉴定透镜", LootRarity.SSR));
        lookup.Add(70, 110001, new ResolvedItemMetadata("同名武器", LootRarity.LE));

        ResolvedItemMetadata meta = LootItemClassifier.ResolveWithAutoProbe(
            lookup, 110001, explicitContentType: null, out int resolvedType);

        Assert.Equal(31, resolvedType);
        Assert.Equal("鉴定透镜", meta.Name);
        Assert.Equal(new[] { (31, 110001L) }, lookup.Queries);
    }

    [Theory]
    [InlineData(70, "炎之弓")]
    [InlineData(80, "骑士铠")]
    [InlineData(90, "星之护符")]
    [InlineData(30, "经验药水")]
    [InlineData(33, "限时道具")]
    public void ResolveWithAutoProbe_ProbesFallbackContentTypesInOrder(int hitType, string expectedName)
    {
        var lookup = new FakeMetadataLookup();
        lookup.Add(hitType, 14000500, new ResolvedItemMetadata(expectedName, LootRarity.LE));

        ResolvedItemMetadata meta = LootItemClassifier.ResolveWithAutoProbe(
            lookup, 14000500, explicitContentType: null, out int resolvedType);

        Assert.Equal(hitType, resolvedType);
        Assert.Equal(expectedName, meta.Name);
        Assert.Equal(LootRarity.LE, meta.Rarity);
    }

    [Fact]
    public void ResolveWithAutoProbe_FallsBackToNetherItemWhenAllMiss()
    {
        var lookup = new FakeMetadataLookup();

        ResolvedItemMetadata meta = LootItemClassifier.ResolveWithAutoProbe(
            lookup, 999999, explicitContentType: null, out int resolvedType);

        Assert.Equal(LootItemClassifier.NetherItemContentType, resolvedType);
        Assert.Equal(string.Empty, meta.Name);
        Assert.Equal(LootRarity.None, meta.Rarity);
        Assert.Equal(
            new[] { 31, 70, 80, 90, 30, 33 },
            lookup.Queries.ConvertAll(q => q.ContentType));
    }

    [Fact]
    public void ResolveWithAutoProbe_ExplicitContentTypeDoesNotCrossProbe()
    {
        var lookup = new FakeMetadataLookup();
        lookup.Add(70, 14000500, new ResolvedItemMetadata("炎之弓", LootRarity.LE));

        ResolvedItemMetadata meta = LootItemClassifier.ResolveWithAutoProbe(
            lookup, 14000500, explicitContentType: 30, out int resolvedType);

        Assert.Equal(30, resolvedType);
        Assert.Equal(string.Empty, meta.Name);
        Assert.Equal(new[] { (30, 14000500L) }, lookup.Queries);
    }
}

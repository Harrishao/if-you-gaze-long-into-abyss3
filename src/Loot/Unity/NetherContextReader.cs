using System.Collections.Generic;
using Absf;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Nether.FloorSelection;
using Project.User;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.Loot.Unity;

public readonly record struct NetherContextSnapshot(
    int? FloorLevel,
    int? FloorIndex,
    LootBattleCategory BattleCategory);

public static class NetherContextReader
{
    private const float FloorMasterCacheSeconds = 30f;

    private static Dictionary<long, int>? _floorTypeByMasterId;
    private static float _lastMasterCacheTime = -999f;

    public static NetherContextSnapshot Read(int questType)
    {
        if (questType != 110 && questType != 111)
        {
            return new NetherContextSnapshot(null, null, LootBattleCategory.Unknown);
        }

        NetherType netherType = questType == 111 ? NetherType.Nether2 : NetherType.Nether1;
        int? floorLevel = null;
        int? floorIndex = null;
        LootBattleCategory category = LootBattleCategory.Unknown;

        try
        {
            EnsureFloorMasterCache();
        }
        catch
        {
            // Master table lookup is optional; fall back to model FloorType if available.
        }

        try
        {
            UserData? userData = Engine.Get<UserData>();
            NetherData? data = userData?.NetherDataStore?.GetNetherData(netherType);
            if (data != null)
            {
                if (data.FloorLevel > 0)
                {
                    floorLevel = data.FloorLevel;
                }

                if (data.FloorIndex >= 0)
                {
                    floorIndex = data.FloorIndex;
                }

                if (data.MNetherMapFloorId > 0)
                {
                    category = ResolveCategory(data.MNetherMapFloorId, fallbackRawFloorType: 0);
                }
            }
        }
        catch
        {
            // Report honest nulls / fall back to scene model below.
        }

        if (!floorLevel.HasValue || category == LootBattleCategory.Unknown)
        {
            try
            {
                var controllers = Resources.FindObjectsOfTypeAll<SubViewController>();
                if (controllers != null)
                {
                    for (int i = 0; i < controllers.Length; i++)
                    {
                        SubViewController? controller = controllers[i];
                        if (controller == null)
                        {
                            continue;
                        }

                        NetherModel? model = controller._netherModel;
                        if (model == null || model.NetherType != netherType)
                        {
                            continue;
                        }

                        NetherFloorModel? currentFloor = model.CurrentFloorModel;
                        if (currentFloor == null)
                        {
                            continue;
                        }

                        if (!floorLevel.HasValue && currentFloor.FloorLevel > 0)
                        {
                            floorLevel = currentFloor.FloorLevel;
                        }

                        if (!floorIndex.HasValue && currentFloor.FloorIndex >= 0)
                        {
                            floorIndex = currentFloor.FloorIndex;
                        }

                        if (category == LootBattleCategory.Unknown)
                        {
                            category = ResolveCategory(currentFloor.MNetherMapFloorId, (int)currentFloor.FloorType);
                        }

                        break;
                    }
                }
            }
            catch
            {
                // Keep whatever honest values were already retrieved.
            }
        }

        return new NetherContextSnapshot(floorLevel, floorIndex, category);
    }

    private static LootBattleCategory ResolveCategory(long mNetherMapFloorId, int fallbackRawFloorType)
    {
        if (mNetherMapFloorId > 0 &&
            _floorTypeByMasterId != null &&
            _floorTypeByMasterId.TryGetValue(mNetherMapFloorId, out int masterType))
        {
            return LootBattleCategoryMapper.FromRawNetherFloorType(masterType);
        }

        return LootBattleCategoryMapper.FromRawNetherFloorType(fallbackRawFloorType);
    }

    private static void EnsureFloorMasterCache()
    {
        float now = Time.unscaledTime;
        if (_floorTypeByMasterId != null && now - _lastMasterCacheTime < FloorMasterCacheSeconds)
        {
            return;
        }

        MasterDataStore? master = Engine.Get<MasterDataStore>();
        if (master == null)
        {
            return;
        }

        Il2CppArrayBase<MNetherMapFloors>? floors = master.GetCache<MNetherMapFloors>();
        if (floors == null || floors.Length == 0)
        {
            return;
        }

        var map = new Dictionary<long, int>(floors.Length);
        for (int i = 0; i < floors.Length; i++)
        {
            MNetherMapFloors? floor = floors[i];
            if (floor == null)
            {
                continue;
            }

            map[floor.id] = floor.type;
        }

        _floorTypeByMasterId = map;
        _lastMasterCacheTime = now;
    }
}

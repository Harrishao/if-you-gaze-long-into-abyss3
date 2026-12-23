using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using BepInEx;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using Project.ContentInfoProvider;
using Project.Master;
using Project.Master.NoaMessagePack;

namespace IfYouGazeLongIntoAbyss3.Loot.Unity;

public sealed class ItemMetadataResolver : IItemMetadataLookup
{
    private readonly Dictionary<(int ContentType, long ContentId), ResolvedItemMetadata> _cache = new();
    private Dictionary<string, string> _translations = new(StringComparer.Ordinal);
    private ContentInfoProviderService? _providerService;
    private bool _providerInitFailed;

    public void LoadTranslations()
    {
        try
        {
            string dir = Path.Combine(Paths.PluginPath, "AbyssMod", "cache", "translations");
            if (!Directory.Exists(dir))
            {
                return;
            }

            string[] files = Directory.GetFiles(dir, "zh_Hans.json", SearchOption.AllDirectories);
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i++)
            {
                try
                {
                    var data = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(files[i]));
                    if (data == null)
                    {
                        continue;
                    }

                    foreach (var kv in data)
                    {
                        if (!string.IsNullOrEmpty(kv.Value))
                        {
                            dict[kv.Key] = kv.Value;
                        }
                    }
                }
                catch
                {
                    // Skip individual malformed translation files.
                }
            }

            _translations = dict;
        }
        catch
        {
            // Translation lookup is strictly optional.
        }
    }

    public ResolvedItemMetadata Resolve(int contentType, long contentId, int dropRarityLevel)
    {
        var key = (contentType, contentId);
        if (_cache.TryGetValue(key, out ResolvedItemMetadata? cached))
        {
            return cached;
        }

        string name = string.Empty;
        LootRarity rarity = LootRarity.None;
        bool? isEquipmentBagFromMaster = null;
        LootEquipmentType? equipmentTypeFromMaster = null;

        try
        {
            ContentInfoProviderService? service = EnsureProviderService();
            IContentInfoProvider? provider = service?.GetProvider((ContentType)contentType);
            if (provider != null)
            {
                try
                {
                    string rawName = provider.GetName(contentId);
                    if (!string.IsNullOrWhiteSpace(rawName))
                    {
                        name = TranslateIfAvailable(rawName);
                    }
                }
                catch
                {
                    // Ignore name resolution failure and let core apply fallback.
                }

                try
                {
                    int rawRarity = (int)provider.GetRarity(contentId);
                    if (rawRarity >= (int)LootRarity.R && rawRarity <= (int)LootRarity.Unique)
                    {
                        rarity = (LootRarity)rawRarity;
                    }
                }
                catch
                {
                    // Ignore rarity resolution failure and let core apply fallback.
                }

                if (contentType == (int)ContentType.NetherItem)
                {
                    var netherProvider = provider.TryCast<NetherItemInfoProvider>();
                    if (netherProvider != null)
                    {
                        try
                        {
                            MItems? mItem = netherProvider._mItems?.Get(contentId);
                            if (mItem != null)
                            {
                                isEquipmentBagFromMaster = mItem.type == (long)ItemType.NetherEquipment;
                            }
                        }
                        catch
                        {
                            // Keep null so core falls back to ID range rule.
                        }

                        if (isEquipmentBagFromMaster == true ||
                            (!isEquipmentBagFromMaster.HasValue && contentId >= LootItemClassifier.MinBagContentId))
                        {
                            try
                            {
                                int rawEquipType = (int)netherProvider.GetEquipmentType(contentId);
                                if (rawEquipType != 0)
                                {
                                    equipmentTypeFromMaster = (LootEquipmentType)rawEquipType;
                                }
                            }
                            catch
                            {
                                // Keep null so core falls back to last-digit rule.
                            }
                        }
                    }
                }
            }
        }
        catch
        {
            // Keep partial/empty metadata so core falls back cleanly.
        }

        var resolved = new ResolvedItemMetadata(name, rarity, isEquipmentBagFromMaster, equipmentTypeFromMaster);
        if (!string.IsNullOrEmpty(name) || rarity != LootRarity.None || isEquipmentBagFromMaster.HasValue)
        {
            _cache[key] = resolved;
        }

        return resolved;
    }

    private ContentInfoProviderService? EnsureProviderService()
    {
        if (_providerService != null)
        {
            return _providerService;
        }

        if (_providerInitFailed)
        {
            return null;
        }

        try
        {
            _providerService = new ContentInfoProviderService();
            return _providerService;
        }
        catch (Exception ex)
        {
            _providerInitFailed = true;
            Plugin.Log.LogWarning($"[LootCapture] ContentInfoProviderService init failed: {ex.Message}");
            return null;
        }
    }

    private string TranslateIfAvailable(string rawName) =>
        _translations.TryGetValue(rawName, out string? translated) && !string.IsNullOrEmpty(translated)
            ? translated
            : rawName;
}

using System;
using System.Collections.Generic;
using System.Text;
using Absf;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Project;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Nether;
using Project.Nether.AbyssCodeSelectPopup;
using Project.NetherTop.AbyssCode;
using Project.User;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Unity;

public static class AbyssCodeObserver
{
    private static readonly object LogLock = new();
    private static readonly Dictionary<NetherType, string> LastInventoryFingerprints = new();
    private static string? _lastSelectPopupFingerprint;

    private static readonly long[] ErosionModifierCodeIds = { 30024L, 40024L, 130024L, 140024L };

    private static readonly NetherCodeCategoryType[] AllCategories =
    {
        NetherCodeCategoryType.Technique,
        NetherCodeCategoryType.Strength,
        NetherCodeCategoryType.ErosionResistance,
        NetherCodeCategoryType.ErosionEnhancement
    };

    public static void ObserveInventoryAndCategoryBenefits(NetherType netherType, NetherDataStore? store)
    {
        if (store == null)
        {
            return;
        }

        try
        {
            var possessedEnum = store.GetPossessionNetherCodeDataEnumerable(netherType);
            if (possessedEnum == null)
            {
                return;
            }

            var list = new Il2CppSystem.Collections.Generic.List<NetherCodeData>(possessedEnum);
            int entries = list.Count;
            int sumAmount = 0;
            int sumLevel = 0;
            var multiItems = new List<string>();
            var erosionItems = new List<string>();

            for (int i = 0; i < list.Count; i++)
            {
                NetherCodeData? data = list[i];
                if (data == null)
                {
                    continue;
                }

                long codeId = data.MNetherCodeId;
                int amt = data.Amount;
                int lv = data.NetherCodeLevel;
                sumAmount += amt;
                sumLevel += lv;

                if (amt > 1 || lv > 1)
                {
                    multiItems.Add($"{codeId}:amt={amt}/lv={lv}");
                }

                for (int e = 0; e < ErosionModifierCodeIds.Length; e++)
                {
                    if (codeId == ErosionModifierCodeIds[e])
                    {
                        erosionItems.Add($"{codeId}:amt={amt}/lv={lv}");
                        break;
                    }
                }
            }

            multiItems.Sort(StringComparer.Ordinal);
            erosionItems.Sort(StringComparer.Ordinal);

            int maxCount = SafeCall(() => store.GetMaxNetherCodeCount(netherType), -1);
            bool isMax = SafeCall(() => store.IsMaxPossessionNetherCodeCount(netherType), false);

            var benefitSb = new StringBuilder();
            try
            {
                var mNetherCodes = Engine.Get<MasterDataStore>()?.GetCache<MNetherCodes>();
                if (mNetherCodes != null && mNetherCodes.Length > 0)
                {
                    Il2CppReferenceArray<MNetherCodes>? mNetherCodesArr = mNetherCodes as Il2CppReferenceArray<MNetherCodes>;
                    if (mNetherCodesArr == null)
                    {
                        mNetherCodesArr = new Il2CppReferenceArray<MNetherCodes>(mNetherCodes.Length);
                        for (int m = 0; m < mNetherCodes.Length; m++)
                        {
                            mNetherCodesArr[m] = mNetherCodes[m];
                        }
                    }

                    var iterArg = list.TryCast<Il2CppSystem.Collections.Generic.IEnumerable<NetherCodeData>>() ?? possessedEnum;
                    var rawDict = NetherUtility.CreateBenefitLevelSumByCategoryFromPossessedCodes(iterArg, mNetherCodesArr);
                    var roDict = rawDict?.TryCast<Il2CppSystem.Collections.Generic.IReadOnlyDictionary<NetherCodeCategoryType, int>>();

                    for (int c = 0; c < AllCategories.Length; c++)
                    {
                        NetherCodeCategoryType cat = AllCategories[c];
                        if (c > 0)
                        {
                            benefitSb.Append(',');
                        }

                        int rawSum = 0;
                        if (rawDict != null)
                        {
                            rawDict.TryGetValue(cat, out rawSum);
                        }

                        string exRaw = roDict != null
                            ? SafeCall(() => NetherUtility.GetExclusiveBenefitLevelRaw(cat, roDict).ToString(), "?")
                            : "n/a";
                        string exLv = roDict != null
                            ? SafeCall(() => NetherUtility.GetExclusiveBenefitLevel(cat, roDict).ToString(), "?")
                            : "n/a";

                        benefitSb.Append(ShortCat(cat)).Append('(').Append(rawSum).Append('/').Append(exRaw).Append('/').Append(exLv).Append(')');
                    }
                }
                else
                {
                    benefitSb.Append("master-unavailable");
                }
            }
            catch (Exception ex)
            {
                benefitSb.Append("err=").Append(ex.Message);
            }

            string summary =
                $"mode={netherType} entries={entries} sumAmt={sumAmount} sumLv={sumLevel} max={maxCount} isMax={isMax} " +
                $"erosion=[{string.Join(";", erosionItems)}] multi=[{string.Join(";", multiItems)}] benefits(raw/exRaw/exLv)=[{benefitSb}]";

            lock (LogLock)
            {
                if (LastInventoryFingerprints.TryGetValue(netherType, out string? prev) &&
                    string.Equals(prev, summary, StringComparison.Ordinal))
                {
                    return;
                }

                LastInventoryFingerprints[netherType] = summary;
            }

            Plugin.Log.LogInfo($"[AbyssCodeObs] Inventory {summary}");
        }
        catch
        {
            // Passive observer must never disrupt gameplay or telemetry reads.
        }
    }

    public static void ObserveCodeSelectPopup(AbyssCodeSelectPopupController? ctrl, AbyssCodeSelectPopup? popup)
    {
        if (ctrl == null || popup == null)
        {
            return;
        }

        try
        {
            NetherType netherType = ctrl._netherType;
            var model = ctrl._model;
            int current = model?.CurrentInfoViewModel?.Current ?? -1;
            int max = model?.CurrentInfoViewModel?.Max ?? -1;
            int remReroll = model?.RemainingReroll ?? -1;
            int maxReroll = model?.MaximumReroll ?? -1;
            bool pendingHap = SafeCall(() => NetherUtility.IsPendingHappeningAbyssCodeSelect(netherType), false);
            bool touchGuard = SafeCall(() => popup._touchGuardRoot != null && popup._touchGuardRoot.activeInHierarchy, false);
            bool recvInter = SafeCall(() => popup._receiveButton != null && popup._receiveButton.interactable, false);
            bool rerollInter = SafeCall(() => popup._rerollButton != null && popup._rerollButton.interactable, false);
            bool declineInter = SafeCall(() => popup._declineButton != null && popup._declineButton.interactable, false);

            var ids = ctrl._selectableMNetherCodeIds;
            var detailVms = model?.DetailViewModels;
            var candParts = new List<string>();
            if (ids != null)
            {
                for (int i = 0; i < ids.Length; i++)
                {
                    long id = ids[i];
                    int rtMax = SafeCall(() => NetherUtility.GetNetherCodeMaxLevel(id), -1);
                    int preview = SafeCall(() => NetherUtility.GetNetherCodeGrantPreviewLevel(id), -1);
                    bool canLvUp = SafeCall(() => NetherUtility.CanLevelUpNetherCode(id), false);
                    bool needsRep = SafeCall(() => NetherUtility.NeedsReplaceBeforeGrantNetherCode(netherType, id), false);
                    bool reqComp = SafeCall(() => NetherUtility.RequiresAbyssCodeGrantCompletion(netherType, id), false);
                    bool hap = SafeCall(() => NetherUtility.IsHappeningMNetherCode(id), false);
                    bool rmHap = SafeCall(() => NetherUtility.CanRemoveHappeningCodeOnGrant(netherType, id), false);

                    string selText = "?";
                    string interText = "?";
                    string t2Text = "?";
                    string t3Text = "?";
                    if (detailVms != null && i < detailVms.Length)
                    {
                        var tuple = detailVms[i];
                        if (tuple != null)
                        {
                            t2Text = tuple.Item2.ToString();
                            t3Text = tuple.Item3.ToString();
                            AbyssCodeThumbnailModel? thumb = tuple.Item1?.ThumbnailModel;
                            if (thumb != null)
                            {
                                selText = thumb.IsSelected.ToString();
                                interText = thumb.IsInteractable.ToString();
                            }
                        }
                    }

                    candParts.Add(
                        $"{id}(rtMax={rtMax},preview={preview},canLvUp={canLvUp},needsRep={needsRep}," +
                        $"reqComp={reqComp},hap={hap},rmHap={rmHap},sel={selText},inter={interText},t2={t2Text},t3={t3Text})");
                }
            }

            string summary =
                $"mode={netherType} slots={current}/{max} reroll={remReroll}/{maxReroll} pendingHap={pendingHap} " +
                $"guard={touchGuard} btn(recv={recvInter},reroll={rerollInter},decline={declineInter}) " +
                $"cands=[{string.Join(" | ", candParts)}]";

            lock (LogLock)
            {
                if (string.Equals(_lastSelectPopupFingerprint, summary, StringComparison.Ordinal))
                {
                    return;
                }

                _lastSelectPopupFingerprint = summary;
            }

            Plugin.Log.LogInfo($"[AbyssCodeObs] SelectPopup {summary}");
        }
        catch
        {
            // Passive observer must never disrupt gameplay or popup reads.
        }
    }

    private static string ShortCat(NetherCodeCategoryType cat) => cat switch
    {
        NetherCodeCategoryType.Technique => "R",
        NetherCodeCategoryType.Strength => "Y",
        NetherCodeCategoryType.ErosionResistance => "B",
        NetherCodeCategoryType.ErosionEnhancement => "P",
        _ => cat.ToString()
    };

    private static T SafeCall<T>(Func<T> fn, T fallback)
    {
        try
        {
            return fn();
        }
        catch
        {
            return fallback;
        }
    }
}
